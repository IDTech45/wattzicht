using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace Wattzicht.Api.Services;

/// <summary>Kale marktprijs (day-ahead) voor één uur.</summary>
/// <param name="StartUtc">Begin van het uur in UTC.</param>
/// <param name="MarketEurPerKwh">Prijs in euro per kWh, inclusief btw, exclusief energiebelasting en opslag.</param>
public sealed record HourPrice(DateTimeOffset StartUtc, decimal MarketEurPerKwh);

/// <summary>Levert uurprijzen voor de Nederlandse markt.</summary>
public interface IPriceProvider
{
    /// <summary>Naam van de bron, voor in de app.</summary>
    string Source { get; }

    /// <summary>Uurprijzen voor vandaag en (zodra gepubliceerd, rond 13:00) morgen. Lege lijst als de bron niet bereikbaar is.</summary>
    Task<IReadOnlyList<HourPrice>> GetPricesAsync(DateOnly today, CancellationToken ct);

    /// <summary>De uurprijzen van een periode die al voorbij is. Lege lijst als de bron niet bereikbaar is.</summary>
    Task<IReadOnlyList<HourPrice>> GetHistoryAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<HourPrice>>([]);
}

/// <summary>
/// Day-ahead prijzen via de openbare EnergyZero-API (geen sleutel nodig).
/// Kwartierprijzen worden gemiddeld tot uurprijzen. Resultaat wordt 30 minuten per dag bewaard.
/// </summary>
public sealed class EnergyZeroPriceProvider(
    IHttpClientFactory httpClientFactory,
    TimeProvider clock,
    ILogger<EnergyZeroPriceProvider> logger) : IPriceProvider
{
    public const string HttpClientName = "energyzero";
    public const string DefaultBaseUrl = "https://api.energyzero.nl/v1/";
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(30);

    private readonly ConcurrentDictionary<DateOnly, (DateTimeOffset FetchedAt, IReadOnlyList<HourPrice> Prices)> _cache = new();

    public string Source => "EnergyZero (day-ahead)";

    public async Task<IReadOnlyList<HourPrice>> GetPricesAsync(DateOnly today, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (_cache.TryGetValue(today, out var cached) && now - cached.FetchedAt < CacheDuration)
        {
            return cached.Prices;
        }

        if (await HaalOpAsync(today, today.AddDays(1), ct) is not { } prices)
        {
            return cached.Prices ?? [];
        }

        _cache[today] = (now, prices);
        return prices;
    }

    // Prijzen van gisteren veranderen niet meer, dus een opgehaalde periode blijft staan tot de dag voorbij is.
    private readonly ConcurrentDictionary<(DateOnly, DateOnly), IReadOnlyList<HourPrice>> _historie = new();

    public async Task<IReadOnlyList<HourPrice>> GetHistoryAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (_historie.TryGetValue((from, to), out var bekend)) return bekend;
        if (await HaalOpAsync(from, to, ct) is not { Count: > 0 } prijzen) return [];

        if (_historie.Count > 40) _historie.Clear();
        _historie[(from, to)] = prijzen;
        return prijzen;
    }

    /// <summary>Haalt de prijzen van een reeks dagen op; <c>null</c> als het mislukt.</summary>
    private async Task<IReadOnlyList<HourPrice>?> HaalOpAsync(DateOnly eerste, DateOnly laatste, CancellationToken ct)
    {
        var from = DutchTime.StartOfLocalDayUtc(eerste);
        var till = DutchTime.StartOfLocalDayUtc(laatste.AddDays(1)).AddMilliseconds(-1);
        var url = "energyprices"
            + "?fromDate=" + Uri.EscapeDataString(from.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture))
            + "&tillDate=" + Uri.EscapeDataString(till.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture))
            + "&interval=4&usageType=1&inclBtw=true";

        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("EnergyZero gaf {Status} voor {Date}", (int)response.StatusCode, eerste);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            return Parse(doc.RootElement);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "Uurprijzen ophalen bij EnergyZero mislukt");
            return null;
        }
    }

    /// <summary>Leest <c>{"Prices":[{"price":0.21,"readingDate":"…Z"}]}</c> en middelt per uur.</summary>
    public static IReadOnlyList<HourPrice> Parse(JsonElement root)
    {
        if (!TryGetPropertyIgnoreCase(root, "Prices", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var perHour = new SortedDictionary<DateTimeOffset, List<decimal>>();
        foreach (var item in items.EnumerateArray())
        {
            if (!TryGetPropertyIgnoreCase(item, "price", out var priceEl)
                || !TryGetPropertyIgnoreCase(item, "readingDate", out var dateEl))
            {
                continue;
            }

            decimal price;
            if (priceEl.ValueKind == JsonValueKind.Number)
            {
                price = priceEl.GetDecimal();
            }
            else if (priceEl.ValueKind != JsonValueKind.String
                || !decimal.TryParse(priceEl.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out price))
            {
                continue;
            }

            if (dateEl.ValueKind != JsonValueKind.String
                || !DateTimeOffset.TryParse(dateEl.GetString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var ts))
            {
                continue;
            }

            var hour = new DateTimeOffset(ts.Year, ts.Month, ts.Day, ts.Hour, 0, 0, TimeSpan.Zero);
            if (!perHour.TryGetValue(hour, out var list))
            {
                perHour[hour] = list = [];
            }

            list.Add(price);
        }

        return perHour
            .Select(kv => new HourPrice(kv.Key, Math.Round(kv.Value.Average(), 5)))
            .ToList();
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }
}
