using Wattzicht.Shared;
using Wattzicht.Shared.Taal;

namespace Wattzicht.Api.Services;

/// <summary>Wat de coach over een woning moet weten, naast de invoer van het gewone advies.</summary>
/// <param name="Advies">De invoer die /advice en /today ook gebruiken; de cijfers mogen elkaar niet tegenspreken.</param>
/// <param name="Vandaag">Vandaag in Nederlandse tijd.</param>
/// <param name="ZelfAandeel">
/// Welk deel van de opwek dit huis de afgelopen weken zelf gebruikte (0 tot 1); <c>null</c> als de
/// meterkast niet gemeten wordt.
/// </param>
/// <param name="LaadpaalNaam">Hoe de bewoner zijn laadpaal noemt; leeg zonder laadpaal.</param>
/// <param name="MaandEur">Wat er deze maand tot nu toe is bespaard.</param>
/// <param name="MaandDagen">Over hoeveel gemeten dagen dat gaat.</param>
/// <param name="Weer">De dagverwachting, voor het weerbeeld per dag.</param>
public sealed record CoachInvoer(
    AdviceInput Advies,
    DateOnly Vandaag,
    double? ZelfAandeel,
    string? LaadpaalNaam,
    decimal MaandEur,
    int MaandDagen,
    IReadOnlyList<DagWeer> Weer);

/// <summary>
/// De energiecoach: één concreet voorstel voor de eerstvolgende dag waar je nog iets aan kunt doen.
///
/// Naast de tab met uurprijzen en vensters, omdat de meeste mensen maar één vraag hebben: wat levert
/// het morgen op en wat moet ik daarvoor doen. De coach geeft dat in twee zinnen, met bedragen die uit
/// dezelfde tarieven en dezelfde verwachting komen als de rest van de app.
///
/// Drie regels die hier vastliggen:
/// een bedrag staat er alleen als we weten waar de stroom heen gaat (zonder meterkast en zonder
/// saldering is dat gokken); een extra bedrag staat er alleen als verschuiven echt iets scheelt; en de
/// maandverwachting staat er pas na vijf gemeten dagen.
/// </summary>
public static class Energiecoach
{
    /// <summary>Vanaf dit uur gaat het over morgen: de zonnige uren van vandaag zijn dan voorbij.</summary>
    public const int VanafMorgenUur = 15;

    /// <summary>Minder gemeten dagen dan dit is te weinig om een maand op door te trekken.</summary>
    public const int MinimumMaandDagen = 5;

    /// <summary>Hoeveel dagen vooruit we de zon laten zien.</summary>
    public const int DagenVooruit = 5;

    /// <summary>Een voordeel kleiner dan dit noemen we niet; daar verzet niemand zijn was voor.</summary>
    public const decimal MinimumExtraEur = 0.10m;

    public static CoachDto Bouw(CoachInvoer invoer)
    {
        ArgumentNullException.ThrowIfNull(invoer);

        var a = invoer.Advies;
        var morgen = DutchTime.LocalHour(a.NowUtc) >= VanafMorgenUur;
        var dag = morgen ? invoer.Vandaag.AddDays(1) : invoer.Vandaag;

        var dagen = Dagen(invoer);
        var kwh = a.HasPv ? dagen.FirstOrDefault(d => d.Datum == dag)?.VerwachtKwh : null;
        var waarde = kwh is { } k ? WaardeEur(k, dag, a.Rates, invoer.ZelfAandeel) : null;

        var maandVerwacht = invoer.MaandDagen >= MinimumMaandDagen && invoer.MaandEur > 0
            ? Math.Round(invoer.MaandEur / invoer.MaandDagen
                         * DateTime.DaysInMonth(invoer.Vandaag.Year, invoer.Vandaag.Month), 2)
            : (decimal?)null;

        var blok = a.HasPv ? ZonnigBlok.VoorDag(a.Forecast ?? [], dag, a.PvPeakKw) : null;
        var actie = blok is not null
            ? ZonActie(invoer, dag, blok)
            : PrijsActie(invoer, dag);

        var (kop, tekst) = Woorden(invoer, morgen, kwh, waarde, actie);

        return new CoachDto(
            Kop: kop,
            Tekst: tekst,
            Actie: actie?.Tekst,
            OverDag: dag,
            VerwachtKwh: kwh,
            VerwachtEur: waarde,
            ExtraEur: actie?.ExtraEur,
            Van: actie?.Van,
            Tot: actie?.Tot,
            Dagen: dagen,
            MaandEur: invoer.MaandEur,
            MaandVerwachtEur: maandVerwacht);
    }

    /// <summary>
    /// Wat de opwek van een dag waard is.
    ///
    /// Zolang gesaldeerd wordt is elke kilowattuur evenveel waard en hoeven we de verdeling niet te
    /// kennen. Daarna wel, en dan geven we zonder meting in de meterkast geen bedrag.
    /// </summary>
    internal static decimal? WaardeEur(double kwh, DateOnly dag, TariffRates rates, double? zelfAandeel)
    {
        var saldering = SavingsCalculator.IsSalderingActive(dag);
        if (zelfAandeel is not { } zelf)
        {
            return saldering && rates.FeedInCostPerKwh == 0
                ? Geld((decimal)kwh * rates.ImportPricePerKwh)
                : null;
        }

        var terugPrijs = (saldering ? rates.ImportPricePerKwh : rates.ExportPricePerKwh) - rates.FeedInCostPerKwh;
        var deel = (decimal)Math.Clamp(zelf, 0, 1);
        return Geld((decimal)kwh * ((deel * rates.ImportPricePerKwh) + ((1 - deel) * terugPrijs)));
    }

    private sealed record Voorstel(string Tekst, decimal? ExtraEur, DateTimeOffset Van, DateTimeOffset Tot);

    /// <summary>Verbruik naar het zonnige blok schuiven.</summary>
    private static Voorstel ZonActie(CoachInvoer invoer, DateOnly dag, ZonBlokDto blok)
    {
        var a = invoer.Advies;
        var start = DutchTime.StartOfLocalDayUtc(dag);
        var van = OpLokaalUur(start, blok.VanUur);
        var tot = OpLokaalUur(start, blok.TotUur);

        // Wat er te verschuiven valt: de auto als er een laadpaal is, anders één beurt van de was.
        var teVerschuiven = a.HasCharger
            ? Math.Min(blok.VerwachtKwh, a.AvgDailyChargedKwh > 0 ? a.AvgDailyChargedKwh : AdviceEngine.DefaultChargeKwh)
            : AdviceEngine.ApplianceKwh;

        var extra = Geld((decimal)teVerschuiven * Math.Max(0m, FeedInCalculator.SelfUseWorthPerKwh(a.Rates, dag)));
        var sleutel = a.HasCharger ? "coach.actie-auto" : "coach.actie-was";
        return Zin(invoer, sleutel, van, tot, extra);
    }

    /// <summary>Geen zon van betekenis: dan telt bij een dynamisch contract het goedkoopste blok van die dag.</summary>
    private static Voorstel? PrijsActie(CoachInvoer invoer, DateOnly dag)
    {
        var a = invoer.Advies;
        if (!a.IsDynamic) return null;

        var uren = a.Prices
            .Where(p => DutchTime.LocalDate(p.StartUtc) == dag && p.StartUtc >= a.NowUtc)
            .OrderBy(p => p.StartUtc)
            .ToList();
        const int lengte = 3;
        if (uren.Count < lengte * 2) return null;

        var blokken = Enumerable.Range(0, uren.Count - lengte + 1)
            .Select(i => uren.Skip(i).Take(lengte).ToList())
            .Where(b => b[^1].StartUtc - b[0].StartUtc == TimeSpan.FromHours(lengte - 1))
            .Select(b => (Van: b[0].StartUtc, Prijs: b.Average(p => p.MarketEurPerKwh)))
            .ToList();
        if (blokken.Count == 0) return null;

        var goedkoop = blokken.MinBy(b => b.Prijs);
        var verschil = blokken.Max(b => b.Prijs) - goedkoop.Prijs;
        if (verschil < DagTip.MinimumPrijsverschil) return null;

        var teVerschuiven = a.HasCharger
            ? (a.AvgDailyChargedKwh > 0 ? a.AvgDailyChargedKwh : AdviceEngine.DefaultChargeKwh)
            : AdviceEngine.ApplianceKwh;
        var sleutel = a.HasCharger ? "coach.actie-auto" : "coach.actie-was";
        return Zin(invoer, sleutel, goedkoop.Van, goedkoop.Van.AddHours(lengte), Geld((decimal)teVerschuiven * verschil));
    }

    private static Voorstel Zin(CoachInvoer invoer, string sleutel, DateTimeOffset van, DateTimeOffset tot, decimal extra)
    {
        var taal = invoer.Advies.Taal;
        var zin = string.Format(Teksten.T(taal, sleutel), Tijd(van), Tijd(tot),
            string.IsNullOrWhiteSpace(invoer.LaadpaalNaam) ? Teksten.T(taal, "coach.laadpaal") : invoer.LaadpaalNaam);
        if (extra < MinimumExtraEur) return new Voorstel(zin, null, van, tot);

        return new Voorstel(zin + " " + string.Format(Teksten.T(taal, "coach.scheelt"), Bedrag(taal, extra)), extra, van, tot);
    }

    private static (string Kop, string Tekst) Woorden(
        CoachInvoer invoer, bool morgen, double? kwh, decimal? waarde, Voorstel? actie)
    {
        var a = invoer.Advies;
        var taal = a.Taal;
        string T(string sleutel, params object[] w) => w.Length == 0
            ? Teksten.T(taal, sleutel)
            : string.Format(Teksten.T(taal, sleutel), w);

        var dagwoord = T(morgen ? "coach.morgen" : "coach.vandaag");

        if (kwh is { } k && k >= 0.5)
        {
            var hoeveel = k.ToString("0.#", Teksten.Cultuur(taal));
            return waarde is { } eur && eur >= 0.05m
                ? (T("coach.kop-bedrag", dagwoord, Bedrag(taal, eur)), T("coach.tekst-opwek", hoeveel))
                : (T("coach.kop-kwh", dagwoord, hoeveel),
                   T(invoer.ZelfAandeel is null ? "coach.tekst-geen-meterkast" : "coach.tekst-opwek", hoeveel));
        }

        if (actie is not null)
        {
            return (T("coach.kop-goedkoop", dagwoord, Tijd(actie.Van), Tijd(actie.Tot)), T("coach.tekst-goedkoop"));
        }

        if (a.HasPv)
        {
            return kwh is null
                ? (T("coach.kop-geen-verwachting"), T("coach.tekst-geen-verwachting"))
                : (T("coach.kop-weinig-zon", dagwoord), T("coach.tekst-weinig-zon"));
        }

        return (T("coach.kop-niets", dagwoord), T(a.IsDynamic ? "coach.tekst-prijzen-vlak" : "coach.tekst-vast-contract"));
    }

    /// <summary>De komende dagen met de verwachte opbrengst van dit dak.</summary>
    private static List<CoachDagDto> Dagen(CoachInvoer invoer)
    {
        var a = invoer.Advies;
        var uit = new List<CoachDagDto>();
        for (var i = 0; i < DagenVooruit; i++)
        {
            var dag = invoer.Vandaag.AddDays(i);
            var uren = (a.Forecast ?? []).Where(u => DutchTime.LocalDate(u.StartUtc) == dag).ToList();
            // Aan de rand van de verwachting staat een halve dag; die zou als een sombere dag lezen.
            double? kwh = a.HasPv && uren.Count >= 20
                ? Math.Round(uren.Sum(u => u.WattPerM2 / 1000.0 * a.PvPeakKw), 1)
                : null;
            var weer = invoer.Weer.FirstOrDefault(w => w.Datum == dag);
            if (kwh is null && weer is null) continue;
            uit.Add(new CoachDagDto(dag, weer?.Soort, weer?.TempMaxC, weer?.ZonUren, kwh));
        }

        return uit;
    }

    private static DateTimeOffset OpLokaalUur(DateTimeOffset startVanDag, int uur)
    {
        // Op de dag dat de klok verzet wordt is het twaalfde uur van de dag niet twaalf uur na middernacht.
        for (var i = uur - 1; i <= uur + 1; i++)
        {
            var moment = startVanDag.AddHours(i);
            if (DutchTime.LocalHour(moment) == uur % 24) return moment;
        }

        return startVanDag.AddHours(uur);
    }

    private static decimal Geld(decimal bedrag) => Math.Round(bedrag, 2, MidpointRounding.AwayFromZero);

    private static string Tijd(DateTimeOffset moment) => DutchTime.ToLocal(moment).ToString("HH:mm");

    private static string Bedrag(string? taal, decimal euro) => "€ " + euro.ToString("0.00", Teksten.Cultuur(taal));
}
