using Wattzicht.Api.Services;
using Wattzicht.Shared;

namespace Wattzicht.Api.Tests;

/// <summary>
/// De energieadviseur: coach, batterijsimulator, contractvergelijking, maandrapport en woningvergelijking.
///
/// Elke uitkomst hier is een bedrag waar iemand een beslissing op neemt. De tests rekenen daarom met de hand
/// voor wat eruit hoort te komen, en leggen vast wanneer er juist géén bedrag mag staan.
/// </summary>
public sealed class EnergieadviseurTests
{
    /// <summary>Levering 30 cent, teruglevering 8 cent, 3 cent terugleverkosten.</summary>
    private static readonly TariffRates Tarief = new(0.30m, 0.08m, FeedInCostPerKwh: 0.03m);

    private static readonly DateOnly Mei = new(2027, 5, 10);

    private static DateTimeOffset Lokaal(DateOnly dag, int uur) => DutchTime.StartOfLocalDayUtc(dag).AddHours(uur);

    /// <summary>Zes dagen verwachting: acht uur zon per dag, op <paramref name="watt"/>.</summary>
    private static List<HourlyIrradiance> Zon(DateOnly vanaf, double watt, int dagen = 6) =>
        Enumerable.Range(0, dagen * 24)
            .Select(i => DutchTime.StartOfLocalDayUtc(vanaf).AddHours(i))
            .Select(t => new HourlyIrradiance(t, DutchTime.LocalHour(t) is >= 10 and < 16 ? watt : 0))
            .ToList();

    private static CoachInvoer Invoer(
        DateTimeOffset nu, bool pv = true, bool paal = true, bool dynamisch = false, double watt = 500,
        double? zelf = 0.4, IReadOnlyList<HourPrice>? prijzen = null, decimal maandEur = 0, int maandDagen = 0, string taal = "nl")
    {
        var vandaag = DutchTime.LocalDate(nu);
        var advies = new AdviceInput(
            nu, prijzen ?? [], pv, false, paal, dynamisch, Tarief,
            AvgDailyChargedKwh: 8, AvgDailyExportKwh: 6, TypicalBatteryKwh: 0,
            Forecast: pv ? Zon(vandaag, watt) : [], PvPeakKw: 4, Taal: taal);
        return new CoachInvoer(advies, vandaag, zelf, paal ? "Oprit" : null, maandEur, maandDagen, []);
    }

    // ---------- coach ----------

    [Fact]
    public void In_de_ochtend_gaat_het_over_vandaag_en_s_middags_over_morgen()
    {
        Assert.Equal(Mei, Energiecoach.Bouw(Invoer(Lokaal(Mei, 8))).OverDag);
        Assert.Equal(Mei.AddDays(1), Energiecoach.Bouw(Invoer(Lokaal(Mei, 16))).OverDag);
    }

    [Fact]
    public void Het_bedrag_klopt_met_de_hand_nagerekend()
    {
        // Zes uur maal 500 W/m² op 4 kWp is 12 kWh. Daarvan 40 procent zelf (30 ct) en 60 procent terug (8 - 3 = 5 ct).
        var uit = Energiecoach.Bouw(Invoer(Lokaal(Mei, 18)));

        Assert.Equal(12.0, uit.VerwachtKwh);
        Assert.Equal((4.8m * 0.30m) + (7.2m * 0.05m), uit.VerwachtEur);
        Assert.Contains("€ 1,80", uit.Kop);
        Assert.StartsWith("Morgen", uit.Kop);
    }

    [Fact]
    public void De_actie_noemt_de_laadpaal_en_wat_het_extra_scheelt()
    {
        // Gemiddeld laadt hij 8 kWh, het blok maakt er 12: dan verschuift er 8, tegen 30 - 5 = 25 cent.
        var uit = Energiecoach.Bouw(Invoer(Lokaal(Mei, 18)));

        Assert.Equal(2.00m, uit.ExtraEur);
        Assert.Contains("Oprit", uit.Actie);
        Assert.Contains("10:00", uit.Actie);
        Assert.Contains("16:00", uit.Actie);
        Assert.Contains("€ 2,00", uit.Actie);
    }

    [Fact]
    public void Zonder_meterkast_na_de_saldering_geen_bedrag_maar_kilowatturen()
    {
        var uit = Energiecoach.Bouw(Invoer(Lokaal(Mei, 18), zelf: null));

        Assert.Null(uit.VerwachtEur);
        Assert.DoesNotContain("€", uit.Kop);
        Assert.Contains("12", uit.Kop);
        Assert.Contains("slimme meter", uit.Tekst);
    }

    [Fact]
    public void Tijdens_de_saldering_is_elke_kilowattuur_evenveel_waard()
    {
        var rates = new TariffRates(0.30m, 0.08m);
        Assert.Equal(3.00m, Energiecoach.WaardeEur(10, new DateOnly(2026, 6, 1), rates, null));
        Assert.Null(Energiecoach.WaardeEur(10, new DateOnly(2027, 1, 1), rates, null));
    }

    [Fact]
    public void Vast_contract_zonder_panelen_belooft_niets()
    {
        var uit = Energiecoach.Bouw(Invoer(Lokaal(Mei, 18), pv: false, paal: false));

        Assert.Null(uit.Actie);
        Assert.Null(uit.VerwachtEur);
        Assert.Contains("vast contract", uit.Tekst);
    }

    [Fact]
    public void Dynamisch_zonder_zon_wijst_het_goedkoopste_blok_aan()
    {
        var nu = Lokaal(Mei, 14);
        var prijzen = Enumerable.Range(0, 34)
            .Select(i => nu.AddHours(i))
            .Select(t => new HourPrice(t, DutchTime.LocalDate(t) == Mei.AddDays(1) && DutchTime.LocalHour(t) is >= 2 and < 5 ? 0.05m : 0.25m))
            .ToList();
        var uit = Energiecoach.Bouw(Invoer(nu.AddHours(2), pv: false, dynamisch: true, prijzen: prijzen));

        Assert.Contains("02:00", uit.Kop);
        Assert.Contains("05:00", uit.Kop);
        Assert.Equal(1.60m, uit.ExtraEur); // 8 kWh maal 20 cent
    }

    [Fact]
    public void De_maandverwachting_wacht_op_vijf_dagen()
    {
        Assert.Null(Energiecoach.Bouw(Invoer(Lokaal(Mei, 18), maandEur: 8, maandDagen: 4)).MaandVerwachtEur);
        Assert.Equal(31.00m, Energiecoach.Bouw(Invoer(Lokaal(Mei, 18), maandEur: 9, maandDagen: 9)).MaandVerwachtEur);
    }

    [Fact]
    public void Vijf_dagen_vooruit_en_geen_halve_dag_aan_de_rand()
    {
        var uit = Energiecoach.Bouw(Invoer(Lokaal(Mei, 8)));
        Assert.Equal(5, uit.Dagen.Count);
        Assert.All(uit.Dagen, d => Assert.Equal(12.0, d.VerwachtKwh));
    }

    [Theory]
    [InlineData("nl")]
    [InlineData("en")]
    [InlineData("tr")]
    public void Elke_taal_geeft_een_volledige_zin(string taal)
    {
        var uit = Energiecoach.Bouw(Invoer(Lokaal(Mei, 18), taal: taal));
        foreach (var zin in new[] { uit.Kop, uit.Tekst, uit.Actie! })
        {
            Assert.False(string.IsNullOrWhiteSpace(zin));
            Assert.DoesNotContain("{", zin);
            Assert.DoesNotContain("coach.", zin);
        }
    }

    // ---------- batterij ----------

    private static List<InsightDay> Dagen(int aantal, double export, double import, double zelf = 4, double auto = 0) =>
        Enumerable.Range(0, aantal)
            .Select(i => new InsightDay(new DateOnly(2026, 1, 1).AddDays(i), zelf + export, zelf, export, import, auto, 0))
            .ToList();

    [Fact]
    public void Batterij_met_prijs_geeft_terugverdientijd()
    {
        // 8 kWh per dag past in 10 kWh, maal 0,9 rendement, maal 365, maal 25 cent = 657 euro.
        var uit = BatterijSimulator.Reken(Dagen(340, 8, 9), Tarief, 10, 6570m);

        Assert.Equal(657m, uit.PerJaarEur);
        Assert.Equal(10.0, uit.TerugverdientijdJaar);
        Assert.True(uit.HeelJaar);
        Assert.True(uit.ZelfvoorzienendMet > uit.ZelfvoorzienendNu);
    }

    [Fact]
    public void Een_grotere_batterij_levert_niets_extra_op_als_er_niet_meer_zon_is()
    {
        var tien = BatterijSimulator.Reken(Dagen(60, 8, 9), Tarief, 10, null);
        var twintig = BatterijSimulator.Reken(Dagen(60, 8, 9), Tarief, 20, null);
        Assert.Equal(tien.PerJaarEur, twintig.PerJaarEur);
        Assert.False(tien.HeelJaar);
        Assert.Null(tien.TerugverdientijdJaar);
    }

    [Fact]
    public void Te_weinig_dagen_geeft_geen_bedrag()
    {
        var uit = BatterijSimulator.Reken(Dagen(5, 8, 9), Tarief, 10, 6000m);
        Assert.Null(uit.PerJaarEur);
        Assert.Null(uit.ZelfvoorzienendMet);
        Assert.Equal(5, uit.Dagen);
    }

    // ---------- contract ----------

    [Fact]
    public void Vast_en_dynamisch_op_dezelfde_uren()
    {
        var start = Lokaal(Mei, 0);
        var uren = Enumerable.Range(0, 240).Select(i => new UurNet(start.AddHours(i), 1.0, 0)).ToList();
        var prijzen = uren.Select(u => new HourPrice(u.StartUtc, 0.10m)).ToList();

        var uit = ContractVergelijker.Reken(uren, prijzen, Tarief, false, 0.13m);

        Assert.True(uit.Genoeg);
        Assert.Equal(72.00m, uit.VastEur);          // 240 x 30 ct
        Assert.Equal(55.20m, uit.DynamischEur);     // 240 x 23 ct
        Assert.Equal(50.40m, uit.PerMaandVerschilEur); // 16,80 over tien dagen, maal drie
    }

    [Fact]
    public void Teruglevering_levert_dynamisch_de_kale_prijs_op()
    {
        var start = Lokaal(Mei, 0);
        var uren = Enumerable.Range(0, 168).Select(i => new UurNet(start.AddHours(i), 0, 1.0)).ToList();
        var prijzen = uren.Select(u => new HourPrice(u.StartUtc, 0.121m)).ToList();

        var uit = ContractVergelijker.Reken(uren, prijzen, Tarief, false, 0.13m);

        Assert.Equal(-8.40m, uit.VastEur);       // 168 x (8 - 3) ct
        Assert.Equal(-16.80m, uit.DynamischEur); // 168 x 10 ct, zonder btw
    }

    [Fact]
    public void Minder_dan_een_week_is_geen_vergelijking()
    {
        var start = Lokaal(Mei, 0);
        var uren = Enumerable.Range(0, 100).Select(i => new UurNet(start.AddHours(i), 1, 0)).ToList();
        var uit = ContractVergelijker.Reken(uren, uren.Select(u => new HourPrice(u.StartUtc, 0.1m)).ToList(), Tarief, false, 0.13m);

        Assert.False(uit.Genoeg);
        Assert.Null(uit.VastEur);
        Assert.Equal(100, uit.UrenGemeten);
    }

    [Fact]
    public void Een_uur_zonder_bekende_prijs_telt_aan_geen_van_beide_kanten()
    {
        var start = Lokaal(Mei, 0);
        var uren = Enumerable.Range(0, 200).Select(i => new UurNet(start.AddHours(i), 1, 0)).ToList();
        var uit = ContractVergelijker.Reken(uren, uren.Take(170).Select(u => new HourPrice(u.StartUtc, 0.1m)).ToList(), Tarief, false, 0.13m);
        Assert.Equal(170, uit.UrenGemeten);
        Assert.Equal(51.00m, uit.VastEur);
    }

    // ---------- maandrapport ----------

    [Fact]
    public void Maandrapport_telt_kosten_en_gemiste_besparing()
    {
        var dagen = Enumerable.Range(0, 10)
            .Select(i => new RapportDag(new InsightDay(Mei.AddDays(i), 10, 4, 6, 5, 3, 0), i == 3 ? 5m : 1m, Tarief))
            .ToList();
        var uit = MaandrapportBouwer.Bouw(new DateOnly(2027, 5, 1), dagen, 12m, 80, 55);

        Assert.Equal(14.00m, uit.BespaardEur);
        Assert.Equal(15.00m, uit.KostenEur);         // 50 kWh x 30 ct
        Assert.Equal(3.00m, uit.TerugleveringEur);   // 60 kWh x 5 ct
        Assert.Equal(50.0, uit.GemistKwh);           // per dag het kleinste van 6 terug en 5 afname
        Assert.Equal(12.50m, uit.GemistEur);         // 50 x 25 ct
        Assert.Equal(Mei.AddDays(3), uit.BesteDag);
    }

    [Fact]
    public void Zonder_meterkast_blijven_kosten_en_gemist_leeg()
    {
        var dagen = new List<RapportDag> { new(new InsightDay(Mei, 10, 0, 0, 0, 0, 0), 0m, Tarief) };
        var uit = MaandrapportBouwer.Bouw(new DateOnly(2027, 5, 1), dagen, null, null, null);

        Assert.False(uit.MeterkastGemeten);
        Assert.Null(uit.KostenEur);
        Assert.Null(uit.GemistEur);
        Assert.Null(uit.BesteDag);
    }

    // ---------- woningvergelijking ----------

    [Fact]
    public void De_auto_telt_niet_mee_in_het_huisverbruik()
    {
        // Per dag 4 zelf + 9 net = 13, waarvan 5 in de auto: 8 kWh huis, dus 2920 per jaar.
        var uit = WoningVergelijker.Reken(Dagen(60, 3, 9, auto: 5), 3);

        Assert.Equal(2920, uit.EigenKwhPerJaar);
        Assert.Equal(2950, uit.GemiddeldKwh);
        Assert.Equal(-1, uit.VerschilProcent);
        Assert.True(uit.ZonderAuto);
    }

    [Fact]
    public void Zonder_aantal_bewoners_geen_oordeel()
    {
        var uit = WoningVergelijker.Reken(Dagen(60, 3, 9), null);
        Assert.NotNull(uit.EigenKwhPerJaar);
        Assert.Null(uit.VerschilProcent);
    }

    [Theory]
    [InlineData(1, 1600)]
    [InlineData(4, 3510)]
    [InlineData(5, 3880)]
    [InlineData(8, 3880)]
    public void De_maatstaf_van_het_nibud(int bewoners, int kwh) => Assert.Equal(kwh, WoningVergelijker.GemiddeldKwh(bewoners));
}
