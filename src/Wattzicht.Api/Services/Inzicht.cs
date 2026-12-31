using Microsoft.EntityFrameworkCore;
using Wattzicht.Api.Connectors;
using Wattzicht.Api.Data;
using Wattzicht.Shared;

namespace Wattzicht.Api.Services;

/// <summary>Wat er in één uur het huis in en uit ging.</summary>
public sealed record UurNet(DateTimeOffset StartUtc, double AfnameKwh, double TerugKwh);

/// <summary>
/// Wat een batterij van een zelf gekozen maat zou doen, met wat hij kost ernaast.
///
/// Dezelfde som als <see cref="BatterijAdvies"/>, maar dan met een schuifje: de vraag van iemand met een
/// offerte is niet "wat doet tien kilowattuur" maar "wat doet die van mij, voor dit geld".
/// </summary>
public static class BatterijSimulator
{
    /// <summary>Vanaf zoveel gemeten dagen zit er een zomer én een winter in en klopt het jaarbedrag.</summary>
    public const int HeelJaarDagen = 330;

    public static BatterijSimulatieDto Reken(
        IReadOnlyList<InsightDay> dagen, TariffRates rates, double kwh, decimal? prijs)
    {
        var bruikbaar = dagen.Where(d => d.ExportKwh > 0 || d.ImportKwh > 0).ToList();
        if (bruikbaar.Count < BatterijAdvies.MinimumDagen)
        {
            return new BatterijSimulatieDto(kwh, prijs, bruikbaar.Count, false, null, null, null, null);
        }

        // De regels van na de saldering: een batterij koop je voor de komende jaren, niet voor gisteren.
        var waarde = FeedInCalculator.SelfUseWorthPerKwh(rates, new DateOnly(2027, 1, 1));
        var verplaatst = bruikbaar.Sum(d => BatterijAdvies.Verplaatst(new BatterijAdvies.Dag(d.ExportKwh, d.ImportKwh), kwh));
        var perJaar = Math.Max(0m, Math.Round((decimal)(verplaatst / bruikbaar.Count * 365) * waarde, 0));

        double? jaren = prijs is > 0 && perJaar > 0 ? Math.Round((double)(prijs.Value / perJaar), 1) : null;

        var afname = bruikbaar.Sum(d => d.ImportKwh);
        var verbruik = afname + bruikbaar.Sum(d => d.SelfUseKwh + d.BatteryDischargedKwh);
        int? nu = null, met = null;
        if (verbruik > 0)
        {
            nu = (int)Math.Round(Math.Clamp(1 - (afname / verbruik), 0, 1) * 100);
            met = (int)Math.Round(Math.Clamp(1 - (Math.Max(0, afname - verplaatst) / verbruik), 0, 1) * 100);
        }

        return new BatterijSimulatieDto(
            kwh, prijs, bruikbaar.Count, bruikbaar.Count >= HeelJaarDagen, perJaar, jaren, nu, met);
    }
}

/// <summary>
/// Vast of dynamisch, nagerekend op de uren die deze woning werkelijk heeft gemeten.
///
/// Geen gemiddeld huishouden en geen leverancier die toevallig betaalt om bovenaan te staan: dezelfde
/// kilowatturen, één keer tegen het eigen vaste tarief en één keer tegen de uurprijs van dat moment.
/// Vaste kosten per maand doen niet mee, want die verschillen per contract en staan op de offerte.
/// </summary>
public static class ContractVergelijker
{
    /// <summary>Een week is het minste waar een doordeweekse dag en een weekend in zitten.</summary>
    public const int MinimumUren = 7 * 24;

    public static ContractVergelijkingDto Reken(
        IReadOnlyList<UurNet> uren, IReadOnlyList<HourPrice> prijzen, TariffRates rates, bool heeftDynamisch, decimal opslagPerKwh)
    {
        var perUur = prijzen.GroupBy(p => p.StartUtc).ToDictionary(g => g.Key, g => g.First().MarketEurPerKwh);
        var samen = uren.Where(u => perUur.ContainsKey(u.StartUtc)).OrderBy(u => u.StartUtc).ToList();

        if (samen.Count < MinimumUren)
        {
            return new ContractVergelijkingDto(
                Genoeg: false, UrenGemeten: samen.Count, UrenNodig: MinimumUren, HeeftDynamisch: heeftDynamisch,
                Van: null, Tot: null, AfnameKwh: 0, TerugKwh: 0, VastEur: null, DynamischEur: null, PerMaandVerschilEur: null);
        }

        // Gerekend met de regels die vanaf 2027 gelden. De vraag "zal ik overstappen" gaat over straks, en met
        // de saldering van vroeger erin komt vast er altijd beter uit dan het nog zal zijn.
        decimal vast = 0, dynamisch = 0;
        foreach (var u in samen)
        {
            var markt = perUur[u.StartUtc];
            vast += ((decimal)u.AfnameKwh * rates.ImportPricePerKwh)
                    - ((decimal)u.TerugKwh * (rates.ExportPricePerKwh - rates.FeedInCostPerKwh));
            // Bij teruglevering krijg je de kale marktprijs: geen energiebelasting en geen btw terug.
            dynamisch += ((decimal)u.AfnameKwh * (markt + opslagPerKwh)) - ((decimal)u.TerugKwh * (markt / 1.21m));
        }

        var dagen = samen.Count / 24.0;
        return new ContractVergelijkingDto(
            Genoeg: true,
            UrenGemeten: samen.Count,
            UrenNodig: MinimumUren,
            HeeftDynamisch: heeftDynamisch,
            Van: DutchTime.LocalDate(samen[0].StartUtc),
            Tot: DutchTime.LocalDate(samen[^1].StartUtc),
            AfnameKwh: Math.Round(samen.Sum(u => u.AfnameKwh), 1),
            TerugKwh: Math.Round(samen.Sum(u => u.TerugKwh), 1),
            VastEur: Math.Round(vast, 2),
            DynamischEur: Math.Round(dynamisch, 2),
            PerMaandVerschilEur: Math.Round((vast - dynamisch) / (decimal)dagen * 30, 2));
    }
}

/// <summary>
/// Het stroomverbruik van dit huis naast dat van een huishouden met evenveel mensen.
///
/// De maatstaf komt van buiten en niet uit onze eigen gebruikers. Dat zijn er te weinig voor een eerlijk
/// gemiddelde, en het zijn mensen met zonnepanelen en een laadpaal, dus geen doorsnee.
/// </summary>
public static class WoningVergelijker
{
    /// <summary>Kilowattuur per jaar: Milieu Centraal en CBS, berekening Nibud, 2026.</summary>
    private static readonly Dictionary<int, int> PerJaar = new() { [1] = 1600, [2] = 2410, [3] = 2950, [4] = 3510, [5] = 3880 };

    public const string Bron = "Nibud 2026 (Milieu Centraal, CBS)";
    public const int MinimumDagen = 30;

    public static int? GemiddeldKwh(int? bewoners) =>
        bewoners is >= 1 ? PerJaar[Math.Min(bewoners.Value, 5)] : null;

    public static WoningVergelijkingDto Reken(IReadOnlyList<InsightDay> dagen, int? bewoners)
    {
        // Alleen dagen waarop de meterkast is gemeten. Zonder dat is het verbruik wat de zon toevallig dekte.
        var gemeten = dagen.Where(d => d.ImportKwh > 0).ToList();
        var maatstaf = GemiddeldKwh(bewoners);
        if (gemeten.Count < MinimumDagen)
        {
            return new WoningVergelijkingDto(bewoners, gemeten.Count, MinimumDagen, null, maatstaf, null, false, Bron);
        }

        // De auto eraf: die zit niet in het gemiddelde, en anders verbruikt iedereen met een laadpaal "te veel".
        var auto = gemeten.Sum(d => d.ChargedKwh);
        var totaal = gemeten.Sum(d => d.SelfUseKwh + d.BatteryDischargedKwh + d.ImportKwh);
        var perJaar = Math.Max(0, totaal - auto) / gemeten.Count * 365;
        int? verschil = maatstaf is { } m ? (int)Math.Round((perJaar - m) / m * 100) : null;

        return new WoningVergelijkingDto(
            bewoners, gemeten.Count, MinimumDagen, Math.Round(perJaar, 0), maatstaf, verschil, auto > 0, Bron);
    }
}

/// <summary>Eén dag voor het maandrapport.</summary>
public sealed record RapportDag(InsightDay Cijfers, decimal BespaardEur, TariffRates Tarief);

/// <summary>Een maand op een rij: wat het kostte, wat het scheelde en wat er bleef liggen.</summary>
public static class MaandrapportBouwer
{
    public static MaandrapportDto Bouw(
        DateOnly maand, IReadOnlyList<RapportDag> dagen, decimal? vorigeMaandEur, double? vorigJaarPvKwh, double? leverancierAfnameKwh)
    {
        var c = dagen.Select(d => d.Cijfers).ToList();
        var meetNet = c.Any(d => d.ImportKwh > 0 || d.ExportKwh > 0);
        var beste = dagen.Where(d => d.BespaardEur > 0).MaxBy(d => d.BespaardEur);

        decimal? kosten = null, terug = null, gemist = null;
        double? gemistKwh = null;
        if (meetNet)
        {
            kosten = Rond(dagen.Sum(d => (decimal)d.Cijfers.ImportKwh * d.Tarief.ImportPricePerKwh));
            terug = Rond(dagen.Sum(d => (decimal)d.Cijfers.ExportKwh
                * ((SavingsCalculator.IsSalderingActive(d.Cijfers.Date) ? d.Tarief.ImportPricePerKwh : d.Tarief.ExportPricePerKwh)
                   - d.Tarief.FeedInCostPerKwh)));

            // Wat er dezelfde dag eerst wegging en later weer van het net moest komen. Dat deel had met een
            // andere timing in huis kunnen blijven; meer niet, en dus noemen we ook niet meer.
            gemistKwh = Math.Round(c.Sum(d => Math.Min(d.ExportKwh, d.ImportKwh)), 1);
            gemist = Rond(dagen.Sum(d => (decimal)Math.Min(d.Cijfers.ExportKwh, d.Cijfers.ImportKwh)
                * Math.Max(0m, FeedInCalculator.SelfUseWorthPerKwh(d.Tarief, d.Cijfers.Date))));
        }

        return new MaandrapportDto(
            Maand: maand,
            Dagen: dagen.Count,
            PvKwh: Math.Round(c.Sum(d => d.PvKwh), 1),
            ZelfKwh: Math.Round(c.Sum(d => d.SelfUseKwh), 1),
            TerugKwh: Math.Round(c.Sum(d => d.ExportKwh), 1),
            AfnameKwh: Math.Round(c.Sum(d => d.ImportKwh), 1),
            GeladenKwh: Math.Round(c.Sum(d => d.ChargedKwh), 1),
            BespaardEur: Rond(dagen.Sum(d => d.BespaardEur)),
            MeterkastGemeten: meetNet,
            KostenEur: kosten,
            TerugleveringEur: terug,
            GemistKwh: gemistKwh,
            GemistEur: gemist,
            BesteDag: beste?.Cijfers.Date,
            BesteDagEur: beste is null ? null : Rond(beste.BespaardEur),
            VorigeMaandEur: vorigeMaandEur is { } v ? Rond(v) : null,
            VorigJaarPvKwh: vorigJaarPvKwh is { } j ? Math.Round(j, 1) : null,
            LeverancierAfnameKwh: leverancierAfnameKwh);
    }

    private static decimal Rond(decimal bedrag) => Math.Round(bedrag, 2, MidpointRounding.AwayFromZero);
}

/// <summary>Haalt uit de metingen wat er per uur het huis in en uit ging.</summary>
public sealed class UurVerbruik(AppDbContext db)
{
    /// <summary>Met minder metingen in een uur is het gemiddelde een momentopname.</summary>
    public const int MinimumMetingen = 4;

    public async Task<List<UurNet>> VanWoningAsync(Guid woning, DateTimeOffset van, DateTimeOffset tot, CancellationToken ct)
    {
        var apparaten = await db.Devices
            .Where(d => d.HouseholdId == woning)
            .Select(d => new { d.Id, d.Type, d.Brand })
            .ToListAsync(ct);

        // De proefwoning heeft geen maanden aan metingen, wel een vaste curve. Dezelfde curve als op de andere schermen.
        if (apparaten.Any(a => a.Brand == DeviceBrand.Demo && a.Type == DeviceType.P1Meter)
            && apparaten.All(a => a.Brand == DeviceBrand.Demo))
        {
            return VanProefwoning(van, tot);
        }

        // De slimme meter gaat voor: die meet het net rechtstreeks. Anders een omvormer of batterij met klemmen.
        // Eén bron, want twee apparaten die allebei het net meten zouden de kilowatturen verdubbelen.
        var volgorde = new[] { DeviceType.P1Meter, DeviceType.Inverter, DeviceType.Battery };
        foreach (var kandidaat in apparaten.Where(a => volgorde.Contains(a.Type)).OrderBy(a => Array.IndexOf(volgorde, a.Type)))
        {
            var metingen = await db.Readings
                .Where(r => r.DeviceId == kandidaat.Id && r.Timestamp >= van && r.Timestamp < tot)
                .Select(r => new { r.Timestamp, r.GridPowerW })
                .ToListAsync(ct);
            if (metingen.All(m => m.GridPowerW == 0)) continue;

            return metingen
                .GroupBy(m => HeelUur(m.Timestamp))
                .Where(g => g.Count() >= MinimumMetingen)
                .Select(g => new UurNet(
                    g.Key,
                    g.Average(m => Math.Max(0, m.GridPowerW)) / 1000,
                    g.Average(m => Math.Max(0, -m.GridPowerW)) / 1000))
                .OrderBy(u => u.StartUtc)
                .ToList();
        }

        return [];
    }

    private static List<UurNet> VanProefwoning(DateTimeOffset van, DateTimeOffset tot)
    {
        var uit = new List<UurNet>();
        for (var uur = HeelUur(van); uur.AddHours(1) <= tot; uur = uur.AddHours(1))
        {
            var watt = Enumerable.Range(0, 4)
                .Select(k => DemoConnector.Simulate(DeviceType.P1Meter, uur.AddMinutes(k * 15), "DEMO-P1-001").GridPowerW)
                .ToList();
            uit.Add(new UurNet(uur, watt.Average(w => Math.Max(0, w)) / 1000, watt.Average(w => Math.Max(0, -w)) / 1000));
        }

        return uit;
    }

    private static DateTimeOffset HeelUur(DateTimeOffset moment)
    {
        var utc = moment.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, TimeSpan.Zero);
    }
}
