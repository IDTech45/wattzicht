using System.Text.Json;

namespace Wattzicht.Api.Services;

/// <summary>
/// Wat een thuis geladen kilowattuur bij LaadCash oplevert, na hun commissie.
///
/// Dit stond hier als vast getal, 11,8 cent, en bleef staan toen de prijs van ERE's daalde. Op 31-12-2026 noemde
/// deze app daardoor bijna het dubbele van wat laadcash.nl zelf zei. Nu komt het van LaadCash; onthouden voor een
/// halve dag, en bij een storing geldt wat we het laatst wisten.
/// </summary>
public sealed class LaadcashTarief(
    IHttpClientFactory http, IConfiguration config, TimeProvider clock, ILogger<LaadcashTarief> logger)
{
    /// <summary>De stand van 31-12-2026: 24 cent per ERE, 13 procent commissie.</summary>
    public const decimal TerugvalPerKwh = 0.069m;

    private static readonly TimeSpan Houdbaar = TimeSpan.FromHours(12);
    private static readonly TimeSpan NaFout = TimeSpan.FromMinutes(30);

    private readonly SemaphoreSlim _slot = new(1, 1);
    private decimal _perKwh = TerugvalPerKwh;
    private DateTimeOffset _tot = DateTimeOffset.MinValue;

    public async Task<decimal> PerKwhAsync(CancellationToken ct = default)
    {
        if (clock.GetUtcNow() < _tot) return _perKwh;
        await _slot.WaitAsync(ct);
        try
        {
            if (clock.GetUtcNow() < _tot) return _perKwh;
            _tot = clock.GetUtcNow() + (await HaalAsync(ct) ? Houdbaar : NaFout);
            return _perKwh;
        }
        finally
        {
            _slot.Release();
        }
    }

    private async Task<bool> HaalAsync(CancellationToken ct)
    {
        try
        {
            var client = http.CreateClient(LaadcashLaaddata.HttpClientName);
            using var tijd = CancellationTokenSource.CreateLinkedTokenSource(ct);
            tijd.CancelAfter(TimeSpan.FromSeconds(8));
            var basis = config["Laadcash:ApiBase"]?.TrimEnd('/') ?? "https://api.laadcash.nl";
            using var json = JsonDocument.Parse(await client.GetStringAsync($"{basis}/api/v1/public/settings", tijd.Token));

            var bruto = json.RootElement.GetProperty("ereMiddenPerKwh").GetDecimal();
            var commissie = json.RootElement.GetProperty("commissionPct").GetDecimal();
            var netto = bruto * (1 - commissie / 100);

            // Een nul of een komma op de verkeerde plek hoort niet als bedrag bij een bewoner op het scherm te komen.
            if (netto is < 0.005m or > 0.5m) throw new InvalidOperationException($"Onwaarschijnlijke prijs: {netto} per kWh");
            _perKwh = Math.Round(netto, 4);
            return true;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Prijs per kWh bij LaadCash ophalen mislukte; we rekenen door met {Prijs}", _perKwh);
            return false;
        }
    }
}
