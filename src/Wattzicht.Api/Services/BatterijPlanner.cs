using Wattzicht.Shared;
using Wattzicht.Shared.Taal;

namespace Wattzicht.Api.Services;

/// <summary>Wat de planner moet weten om de thuisbatterij in te plannen.</summary>
/// <param name="NowUtc">Nu.</param>
/// <param name="HorizonUren">Hoeveel uur vooruit er gepland wordt.</param>
/// <param name="CapaciteitKwh">Bruikbare inhoud van de batterij.</param>
/// <param name="StandKwh">Wat er nu in zit.</param>
/// <param name="VermogenKw">Laad- en ontlaadvermogen.</param>
/// <param name="Prices">Uurprijzen van de markt. Leeg = geen prijzen bekend.</param>
/// <param name="Forecast">Verwachte zonnestraling per uur.</param>
/// <param name="PvPeakKw">Piekvermogen van de panelen.</param>
/// <param name="VerbruikPerUurKwh">Wat het huis zelf per uur gebruikt, los van auto en batterij.</param>
/// <param name="IsDynamic">Dynamisch contract: dan verschilt de prijs per uur.</param>
/// <param name="Rates">Het tarief van deze woning.</param>
/// <param name="SurchargePerKwh">Energiebelasting en opslag bovenop de marktprijs.</param>
/// <param name="Rendement">Wat er heen en terug door de batterij overblijft.</param>
/// <param name="Taal">De taal van de aanvrager (nl, en, tr). Leeg is Nederlands.</param>
public sealed record BatterijPlanInput(
    DateTimeOffset NowUtc,
    double CapaciteitKwh,
    double StandKwh,
    double VermogenKw,
    IReadOnlyList<HourPrice> Prices,
    IReadOnlyList<HourlyIrradiance> Forecast,
    double PvPeakKw,
    double VerbruikPerUurKwh,
    bool IsDynamic,
    TariffRates Rates,
    int HorizonUren = 24,
    decimal SurchargePerKwh = AdviceEngine.DefaultSurchargePerKwh,
    double Rendement = BatterijAdvies.Rendement,
    string? Taal = null);

/// <summary>
/// Wanneer laadt en ontlaadt de thuisbatterij het voordeligst?
///
/// Waarom dit naast <see cref="BatterijAdvies"/> staat: die rekent uit wát een batterij zou hebben
/// opgeleverd, voor wie er nog over nadenkt. Deze planner is voor de bewoner die er al een heeft
/// hangen en morgen wil weten wat hij ermee moet. Dat is een andere vraag met een ander antwoord.
///
/// Het wordt pas echt interessant bij een dynamisch contract met zonnepanelen erbij, want dan
/// spelen er drie dingen tegelijk en trekken ze niet dezelfde kant op.
///
/// Het eerste is de zon. Een kilowattuur dat je zelf opwekt en in de batterij stopt kost je alleen
/// wat je er anders voor terug had gekregen, en dat is bijna niets. Zonneoverschot hoort dus eerst
/// in de batterij voordat je ook maar overweegt iets van het net te kopen.
///
/// Het tweede is het prijsverschil. Met een dynamisch contract kan het 's nachts een paar cent
/// kosten en in de avondspits het drievoudige. Dan loont het om bij te kopen als het goedkoop is.
///
/// Het derde is het rendement. Heen en terug door een batterij kost ongeveer tien procent, dus het
/// prijsverschil moet dat eerst goedmaken. Een planner die dat vergeet laat je stroom rondpompen
/// voor niets.
///
/// Hoe hij kiest: alle uren waarin het huis meer gebruikt dan de zon levert zijn kandidaten om uit
/// de batterij te dekken, en alle uren ervoor zijn kandidaten om te laden. Van alle combinaties
/// pakt hij steeds het paar waar het meeste aan te verdienen is, zolang er winst in zit. Omdat
/// zonneoverschot als allergoedkoopste laadbron meedoet, komt dat vanzelf eerst aan de beurt en
/// koopt hij alleen bij als het verschil groot genoeg is.
///
/// Rekent alleen, stuurt niets aan. Wat er met het plan gebeurt bepaalt de bewoner, of zijn eigen
/// batterijsoftware.
/// </summary>
public static class BatterijPlanner
{
    /// <summary>Hoeveel kWh een uur vol zon per kWp oplevert. 1000 W/m² is de standaard testwaarde.</summary>
    public const double ReferenceIrradiance = ChargePlanner.ReferenceIrradiance;

    /// <summary>Verlies tussen paneel en huis: omvormer en kabels.</summary>
    public const double SystemEfficiency = ChargePlanner.SystemEfficiency;

    /// <summary>Onder deze straling (W/m²) rekenen we niet op zon; dat is schemer.</summary>
    public const double MinUsefulIrradiance = ChargePlanner.MinUsefulIrradiance;

    /// <summary>Kleiner dan dit noemen we nul; anders blijft de planner op afrondingsresten doorrekenen.</summary>
    private const double Drempel = 0.01;

    /// <summary>Wat de batterij in één uur doet.</summary>
    /// <param name="StartUtc">Begin van het uur.</param>
    /// <param name="LadenUitZonKwh">Wat er uit eigen overschot in gaat.</param>
    /// <param name="LadenUitNetKwh">Wat er van het net bij gekocht wordt.</param>
    /// <param name="OntladenKwh">Wat de batterij dat uur aan het huis levert.</param>
    /// <param name="PrijsPerKwh">De all-in prijs van stroom in dat uur.</param>
    public sealed record Uur(
        DateTimeOffset StartUtc,
        double LadenUitZonKwh,
        double LadenUitNetKwh,
        double OntladenKwh,
        decimal PrijsPerKwh);

    /// <summary>Het plan en wat het oplevert.</summary>
    /// <param name="Uren">Alleen de uren waarin de batterij iets doet, op tijd gesorteerd.</param>
    /// <param name="UitZonKwh">Totaal uit eigen zon geladen.</param>
    /// <param name="UitNetKwh">Totaal van het net geladen.</param>
    /// <param name="OntladenKwh">Totaal geleverd aan het huis.</param>
    /// <param name="KostenZonderPlanEur">Wat de stroom kost als de batterij niets doet.</param>
    /// <param name="KostenMetPlanEur">Wat de stroom kost met dit plan.</param>
    /// <param name="BesparingEur">Het verschil.</param>
    /// <param name="Uitleg">Eén zin voor in de app.</param>
    public sealed record Plan(
        IReadOnlyList<Uur> Uren,
        double UitZonKwh,
        double UitNetKwh,
        double OntladenKwh,
        decimal KostenZonderPlanEur,
        decimal KostenMetPlanEur,
        decimal BesparingEur,
        string Uitleg);

    /// <summary>Een leeg plan; geen batterij, geen uren of niets te verdienen.</summary>
    private static Plan Leeg(string? taal, string sleutel) =>
        new([], 0, 0, 0, 0, 0, 0, Teksten.T(taal, sleutel));

    public static Plan Build(BatterijPlanInput input)
    {
        if (input.CapaciteitKwh <= Drempel || input.VermogenKw <= Drempel)
        {
            return Leeg(input.Taal, "batterijplan.geen-batterij");
        }

        var uren = Uurlijst(input);
        if (uren.Count == 0)
        {
            return Leeg(input.Taal, "batterijplan.geen-uren");
        }

        var perUur = input.VermogenKw;
        var rendement = Math.Clamp(input.Rendement, 0.1, 1.0);
        var capaciteit = input.CapaciteitKwh;

        // Wat er aan het begin van elk uur in de batterij zit. Begint bij de huidige stand en
        // verandert zodra we een overdracht inplannen.
        var stand = new double[uren.Count + 1];
        for (var i = 0; i <= uren.Count; i++) stand[i] = Math.Clamp(input.StandKwh, 0, capaciteit);

        var laadZon = new double[uren.Count];
        var laadNet = new double[uren.Count];
        var ontlaad = new double[uren.Count];

        // Wat er nu al in zit telt als een laadbron die niets meer kost: dat is betaald. Zonder
        // deze bron zou een volle batterij blijven staan, omdat elk plan dan met laden moet
        // beginnen. Precies dat ging mis en daarom staat hij er apart in.
        var voorraad = Math.Clamp(input.StandKwh, 0, capaciteit);

        // Zoek steeds het beste paar: laden in uur A, leveren in uur B. Stopt zodra er niets meer
        // te verdienen valt. Het aantal rondes is begrensd door uren × uren, dus dit loopt niet weg.
        for (var ronde = 0; ronde < uren.Count * uren.Count; ronde++)
        {
            var besteWinst = 0m;
            var besteA = -2;
            var besteB = -1;
            var besteHoeveelheid = 0d;
            var besteUitZon = false;

            for (var b = 1; b < uren.Count; b++)
            {
                var tekortOver = uren[b].TekortKwh - ontlaad[b];
                var ontlaadRuimte = Math.Min(tekortOver, perUur - ontlaad[b]);
                if (ontlaadRuimte <= Drempel) continue;

                // a = -1 is de voorraad die er al in zit: geen laadvermogen nodig, geen ruimte
                // nodig, en hij kost niets meer.
                for (var a = -1; a < b; a++)
                {
                    if (a < 0)
                    {
                        if (voorraad <= Drempel) continue;
                        if ((decimal)rendement * uren[b].NetPrijs <= 0m) continue;

                        var uitVoorraad = Math.Min(voorraad, ontlaadRuimte / rendement);
                        if (uitVoorraad <= Drempel) continue;

                        var winstVoorraad = (decimal)uitVoorraad * (decimal)rendement * uren[b].NetPrijs;
                        if (winstVoorraad <= besteWinst) continue;

                        besteWinst = winstVoorraad;
                        besteA = a;
                        besteB = b;
                        besteHoeveelheid = uitVoorraad;
                        besteUitZon = false;
                        continue;
                    }

                    var geladen = laadZon[a] + laadNet[a];
                    var laadRuimte = perUur - geladen;
                    if (laadRuimte <= Drempel) continue;

                    // Ruimte in de batterij tussen laden en leveren: op geen enkel moment mag hij
                    // voller worden dan hij is.
                    var ruimte = capaciteit;
                    for (var t = a + 1; t <= b; t++) ruimte = Math.Min(ruimte, capaciteit - stand[t]);
                    if (ruimte <= Drempel) continue;

                    // Overschot is de goedkoopste bron en gaat voor. Pas als dat op is kijken we
                    // of bijkopen van het net nog loont.
                    var zonOver = Math.Max(0, uren[a].OverschotKwh - laadZon[a]);
                    var uitZon = zonOver > Drempel;
                    var bronPrijs = uitZon ? uren[a].TerugleverPrijs : uren[a].NetPrijs;
                    var bronRuimte = uitZon ? Math.Min(zonOver, laadRuimte) : laadRuimte;

                    // Het rendement moet eerst goedgemaakt worden: anders pomp je stroom rond.
                    var opbrengstPerOpgeslagenKwh = (decimal)rendement * uren[b].NetPrijs;
                    if (opbrengstPerOpgeslagenKwh <= bronPrijs) continue;

                    var opslaan = Math.Min(bronRuimte, Math.Min(ruimte, ontlaadRuimte / rendement));
                    if (opslaan <= Drempel) continue;

                    var winst = (decimal)opslaan * (opbrengstPerOpgeslagenKwh - bronPrijs);
                    if (winst <= besteWinst) continue;

                    besteWinst = winst;
                    besteA = a;
                    besteB = b;
                    besteHoeveelheid = opslaan;
                    besteUitZon = uitZon;
                }
            }

            if (besteB < 0) break;

            ontlaad[besteB] += besteHoeveelheid * rendement;

            if (besteA < 0)
            {
                // Uit de voorraad: de batterij wordt leger vanaf het uur erna.
                voorraad -= besteHoeveelheid;
                for (var t = besteB + 1; t <= uren.Count; t++) stand[t] -= besteHoeveelheid;
                continue;
            }

            if (besteUitZon) laadZon[besteA] += besteHoeveelheid;
            else laadNet[besteA] += besteHoeveelheid;

            // Laden in A en leveren in B: daartussen staat hij voller, daarna weer even vol.
            for (var t = besteA + 1; t <= besteB; t++) stand[t] += besteHoeveelheid;
        }

        return Samenstellen(input, uren, laadZon, laadNet, ontlaad);
    }

    /// <summary>Wat het plan kost en oplevert, en de zin eronder.</summary>
    private static Plan Samenstellen(
        BatterijPlanInput input,
        IReadOnlyList<UurFeiten> uren,
        double[] laadZon,
        double[] laadNet,
        double[] ontlaad)
    {
        var regels = new List<Uur>();
        var zonder = 0m;
        var met = 0m;

        for (var i = 0; i < uren.Count; i++)
        {
            var u = uren[i];

            // Zonder plan: elk tekort koop je van het net, elk overschot gaat terug tegen de
            // terugleververgoeding (en kost eventueel terugleverkosten).
            zonder += ((decimal)u.TekortKwh * u.NetPrijs) - ((decimal)u.OverschotKwh * u.TerugleverPrijs);

            // Met plan: het tekort dat de batterij dekt koop je niet, het overschot dat erin gaat
            // lever je niet terug, en wat je bijkoopt betaal je tegen de prijs van dat uur.
            var tekortVanNet = Math.Max(0, u.TekortKwh - ontlaad[i]);
            var overschotNaarNet = Math.Max(0, u.OverschotKwh - laadZon[i]);
            met += ((decimal)(tekortVanNet + laadNet[i]) * u.NetPrijs)
                 - ((decimal)overschotNaarNet * u.TerugleverPrijs);

            if (laadZon[i] + laadNet[i] + ontlaad[i] > Drempel)
            {
                regels.Add(new Uur(
                    u.StartUtc,
                    Afronden(laadZon[i]),
                    Afronden(laadNet[i]),
                    Afronden(ontlaad[i]),
                    u.NetPrijs));
            }
        }

        var uitZon = laadZon.Sum();
        var uitNet = laadNet.Sum();
        var geleverd = ontlaad.Sum();
        var besparing = zonder - met;

        return new Plan(
            regels,
            Afronden(uitZon),
            Afronden(uitNet),
            Afronden(geleverd),
            Geld(zonder),
            Geld(met),
            Geld(besparing),
            Uitleg(input, uitZon, uitNet, besparing));
    }

    private static string Uitleg(BatterijPlanInput input, double uitZon, double uitNet, decimal besparing)
    {
        var cultuur = Teksten.Cultuur(input.Taal);

        if (uitZon + uitNet <= Drempel)
        {
            return Teksten.T(input.Taal, "batterijplan.niets-te-verdienen");
        }

        if (uitNet <= Drempel)
        {
            return string.Format(cultuur, Teksten.T(input.Taal, "batterijplan.alleen-zon"),
                Afronden(uitZon), Geld(besparing));
        }

        if (!input.IsDynamic)
        {
            return string.Format(cultuur, Teksten.T(input.Taal, "batterijplan.vast-tarief"),
                Afronden(uitZon + uitNet), Geld(besparing));
        }

        return string.Format(cultuur, Teksten.T(input.Taal, "batterijplan.zon-en-net"),
            Afronden(uitZon), Afronden(uitNet), Geld(besparing));
    }

    /// <summary>Wat er per uur te verwachten valt: zon, verbruik en de prijs.</summary>
    /// <param name="StartUtc">Begin van het uur.</param>
    /// <param name="OverschotKwh">Zon die het huis dat uur niet zelf opmaakt.</param>
    /// <param name="TekortKwh">Verbruik dat de zon dat uur niet dekt.</param>
    /// <param name="NetPrijs">All-in prijs van een kilowattuur van het net.</param>
    /// <param name="TerugleverPrijs">Wat teruglevering dat uur oplevert; dat loop je mis als je opslaat.</param>
    private sealed record UurFeiten(
        DateTimeOffset StartUtc,
        double OverschotKwh,
        double TekortKwh,
        decimal NetPrijs,
        decimal TerugleverPrijs);

    private static List<UurFeiten> Uurlijst(BatterijPlanInput input)
    {
        // Afronden naar het hele uur, en helemaal: een DateTimeOffset telt in ticks, en een restje
        // van een microseconde maakt dat geen enkele prijs bij een uur gevonden wordt. Diezelfde
        // fout kostte de laadplanner in november een werkend advies.
        var utc = input.NowUtc.UtcDateTime;
        var start = new DateTimeOffset(utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerHour)), TimeSpan.Zero);

        var verbruik = Math.Max(0, input.VerbruikPerUurKwh);
        var lijst = new List<UurFeiten>(Math.Max(0, input.HorizonUren));

        for (var i = 0; i < Math.Max(0, input.HorizonUren); i++)
        {
            var uur = start.AddHours(i);
            var zon = ZonInDitUur(input, uur);

            var netPrijs = input.IsDynamic
                ? MarktPrijs(input, uur) + input.SurchargePerKwh
                : input.Rates.ImportPricePerKwh;

            // Teruglevering levert de vergoeding op, min de terugleverkosten die de leverancier
            // rekent. Bij een negatieve uitkomst is teruglevering duurder dan weggooien; opslaan
            // is dan gratis en dat hoort de planner te weten.
            var terug = input.Rates.ExportPricePerKwh - input.Rates.FeedInCostPerKwh;

            lijst.Add(new UurFeiten(
                uur,
                Math.Max(0, zon - verbruik),
                Math.Max(0, verbruik - zon),
                netPrijs,
                terug));
        }

        return lijst;
    }

    private static double ZonInDitUur(BatterijPlanInput input, DateTimeOffset uur)
    {
        if (input.PvPeakKw <= 0) return 0;

        var straling = input.Forecast.FirstOrDefault(f => f.StartUtc == uur)?.WattPerM2 ?? 0;
        if (straling < MinUsefulIrradiance) return 0;

        return input.PvPeakKw * (straling / ReferenceIrradiance) * SystemEfficiency;
    }

    private static decimal MarktPrijs(BatterijPlanInput input, DateTimeOffset uur)
    {
        var prijs = input.Prices.FirstOrDefault(p => p.StartUtc == uur);

        // Verder weg dan de dag-vooruitmarkt reikt: dan rekenen we met het gemiddelde van wat we
        // wél weten. Beter een schatting dan het uur overslaan.
        return prijs?.MarketEurPerKwh
               ?? (input.Prices.Count > 0 ? input.Prices.Average(p => p.MarketEurPerKwh) : 0m);
    }

    private static double Afronden(double kwh) => Math.Round(kwh, 2, MidpointRounding.AwayFromZero);

    private static decimal Geld(decimal bedrag) => Math.Round(bedrag, 2, MidpointRounding.AwayFromZero);
}
