using Wattzicht.Api.Services;

namespace Wattzicht.Api.Tests;

/// <summary>
/// De thuisbatterij inplannen bij een dynamisch contract.
///
/// Dit is de rekenkant van de vraag die een bewoner met panelen, een batterij en een uurtarief
/// echt heeft: wanneer laad ik hem, en wanneer laat ik hem het huis voeden? Daar trekken drie
/// dingen aan dezelfde batterij, en de tests hieronder leggen vast dat ze in die volgorde winnen.
///
/// Eerst de zon: eigen overschot opslaan kost alleen de terugleververgoeding die je misloopt, en
/// dat is bijna niets. Dan het prijsverschil: bijkopen in de nacht om de avondspits te dekken mag,
/// maar alleen als het verschil groot genoeg is. En dat laatste is de derde: heen en terug door een
/// batterij kost ongeveer tien procent, en een planner die dat vergeet laat stroom rondpompen voor
/// niets.
/// </summary>
public sealed class BatterijPlannerTests
{
    private static readonly DateTimeOffset Nu = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly TariffRates Vast = new(0.28m, 0.08m);

    /// <summary>Prijzen per uur vanaf nu; de lijst mag korter zijn dan de horizon.</summary>
    private static List<HourPrice> Prijzen(params decimal[] perUur) =>
        [.. perUur.Select((p, i) => new HourPrice(Nu.AddHours(i), p))];

    /// <summary>Straling per uur vanaf nu, in W/m².</summary>
    private static List<HourlyIrradiance> Zon(params double[] perUur) =>
        [.. perUur.Select((w, i) => new HourlyIrradiance(Nu.AddHours(i), w))];

    private static BatterijPlanInput Input(
        IReadOnlyList<HourPrice>? prijzen = null,
        IReadOnlyList<HourlyIrradiance>? zon = null,
        double capaciteit = 10,
        double stand = 0,
        double vermogen = 3,
        double pvPiek = 0,
        double verbruikPerUur = 1,
        bool dynamisch = true,
        int horizon = 6,
        TariffRates? tarief = null) =>
        new(
            NowUtc: Nu,
            CapaciteitKwh: capaciteit,
            StandKwh: stand,
            VermogenKw: vermogen,
            Prices: prijzen ?? [],
            Forecast: zon ?? [],
            PvPeakKw: pvPiek,
            VerbruikPerUurKwh: verbruikPerUur,
            IsDynamic: dynamisch,
            Rates: tarief ?? Vast,
            HorizonUren: horizon,
            SurchargePerKwh: 0m);

    // ---- Het prijsverschil -----------------------------------------------

    [Fact]
    public void Laadt_in_het_goedkope_uur_en_levert_in_het_dure_uur()
    {
        // Twee uur goedkoop, dan twee uur duur. Het huis gebruikt elk uur 1 kWh.
        var plan = BatterijPlanner.Build(Input(
            prijzen: Prijzen(0.05m, 0.05m, 0.50m, 0.50m),
            horizon: 4));

        var laden = plan.Uren.Where(u => u.LadenUitNetKwh > 0).ToList();
        var leveren = plan.Uren.Where(u => u.OntladenKwh > 0).ToList();

        Assert.NotEmpty(laden);
        Assert.NotEmpty(leveren);
        Assert.All(laden, u => Assert.True(u.PrijsPerKwh <= 0.05m));
        Assert.All(leveren, u => Assert.True(u.PrijsPerKwh >= 0.50m));
        Assert.True(plan.BesparingEur > 0);
    }

    /// <summary>
    /// De grens die het eerlijk houdt. Bij een verschil dat het rendement niet haalt hoort de
    /// planner niets te doen; anders koop je stroom om hem met verlies weer te gebruiken.
    /// </summary>
    [Fact]
    public void Doet_niets_als_het_prijsverschil_het_rendement_niet_haalt()
    {
        // 0,20 kopen om straks 0,21 te besparen: met tien procent verlies levert dat niets op.
        var plan = BatterijPlanner.Build(Input(
            prijzen: Prijzen(0.20m, 0.20m, 0.21m, 0.21m),
            horizon: 4));

        Assert.Empty(plan.Uren);
        Assert.Equal(0m, plan.BesparingEur);
        Assert.Equal(0, plan.UitNetKwh);
    }

    [Fact]
    public void Een_vlakke_prijs_geeft_geen_plan()
    {
        var plan = BatterijPlanner.Build(Input(
            prijzen: Prijzen(0.25m, 0.25m, 0.25m, 0.25m),
            horizon: 4));

        Assert.Empty(plan.Uren);
        Assert.Equal(0m, plan.BesparingEur);
    }

    // ---- De zon -----------------------------------------------------------

    /// <summary>
    /// Eigen overschot is de goedkoopste bron die er is: het kost alleen de terugleververgoeding
    /// die je misloopt. Dat hoort dus vóór bijkopen te komen, ook als het net dat uur goedkoop is.
    /// </summary>
    [Fact]
    public void Slaat_eigen_overschot_op_voordat_hij_iets_bijkoopt()
    {
        // Uur 0 en 1 vol zon bij een huis dat 1 kWh gebruikt; uur 4 en 5 duur en zonder zon.
        var plan = BatterijPlanner.Build(Input(
            prijzen: Prijzen(0.10m, 0.10m, 0.10m, 0.10m, 0.60m, 0.60m),
            zon: Zon(1000, 1000, 0, 0, 0, 0),
            pvPiek: 4,
            verbruikPerUur: 1,
            horizon: 6));

        Assert.True(plan.UitZonKwh > 0, "eigen zon hoort als eerste in de batterij te gaan");
        Assert.True(plan.UitZonKwh >= plan.UitNetKwh);
        Assert.True(plan.BesparingEur > 0);
    }

    /// <summary>
    /// Zonder zon en zonder prijsverschil valt er niets te halen, ook al staat er een grote
    /// batterij. Dat moet de app gewoon zeggen in plaats van een plan te verzinnen.
    /// </summary>
    [Fact]
    public void Zegt_het_eerlijk_als_er_niets_te_verdienen_valt()
    {
        var plan = BatterijPlanner.Build(Input(
            prijzen: Prijzen(0.25m, 0.25m, 0.25m, 0.25m),
            horizon: 4));

        Assert.Contains("niets te verdienen", plan.Uitleg);
    }

    // ---- De grenzen van het apparaat --------------------------------------

    [Fact]
    public void Laadt_nooit_meer_dan_het_vermogen_per_uur()
    {
        var plan = BatterijPlanner.Build(Input(
            prijzen: Prijzen(0.02m, 0.02m, 0.90m, 0.90m),
            vermogen: 2.5,
            verbruikPerUur: 5,
            horizon: 4));

        Assert.All(plan.Uren, u => Assert.True(u.LadenUitZonKwh + u.LadenUitNetKwh <= 2.5 + 0.001));
        Assert.All(plan.Uren, u => Assert.True(u.OntladenKwh <= 2.5 + 0.001));
    }

    [Fact]
    public void Laadt_nooit_meer_dan_er_in_past()
    {
        var plan = BatterijPlanner.Build(Input(
            prijzen: Prijzen(0.02m, 0.02m, 0.02m, 0.90m, 0.90m, 0.90m),
            capaciteit: 3,
            vermogen: 5,
            verbruikPerUur: 10,
            horizon: 6));

        // Alles wat erin gaat voordat er iets uit komt, past samen in de batterij.
        var eersteOntlading = plan.Uren.FirstOrDefault(u => u.OntladenKwh > 0);
        Assert.NotNull(eersteOntlading);

        var ervoor = plan.Uren
            .Where(u => u.StartUtc < eersteOntlading!.StartUtc)
            .Sum(u => u.LadenUitZonKwh + u.LadenUitNetKwh);

        Assert.True(ervoor <= 3 + 0.001, $"er ging {ervoor} kWh in een batterij van 3 kWh");
    }

    /// <summary>Een batterij die al vol staat hoeft niets bij te kopen om de dure uren te dekken.</summary>
    [Fact]
    public void Een_volle_batterij_koopt_niets_bij()
    {
        var plan = BatterijPlanner.Build(Input(
            prijzen: Prijzen(0.10m, 0.10m, 0.80m, 0.80m),
            capaciteit: 10,
            stand: 10,
            vermogen: 3,
            verbruikPerUur: 1,
            horizon: 4));

        Assert.Equal(0, plan.UitNetKwh);
        Assert.True(plan.OntladenKwh > 0);
    }

    [Fact]
    public void Zonder_batterij_komt_er_geen_plan()
    {
        var plan = BatterijPlanner.Build(Input(capaciteit: 0, prijzen: Prijzen(0.05m, 0.50m), horizon: 2));

        Assert.Empty(plan.Uren);
        Assert.Contains("geen thuisbatterij", plan.Uitleg);
    }

    // ---- Terugleverkosten -------------------------------------------------

    /// <summary>
    /// Rekent de leverancier terugleverkosten die hoger zijn dan de vergoeding, dan levert
    /// teruglevering geld op in plaats van op. Opslaan is dan altijd beter, en dat hoort de
    /// planner mee te nemen.
    /// </summary>
    [Fact]
    public void Terugleverkosten_maken_opslaan_aantrekkelijker()
    {
        var duurTerugleveren = new TariffRates(0.28m, 0.05m, FeedInCostPerKwh: 0.15m);

        var plan = BatterijPlanner.Build(Input(
            prijzen: Prijzen(0.10m, 0.10m, 0.12m, 0.12m),
            zon: Zon(1000, 1000, 0, 0),
            pvPiek: 4,
            verbruikPerUur: 1,
            tarief: duurTerugleveren,
            horizon: 4));

        Assert.True(plan.UitZonKwh > 0, "met terugleverkosten is opslaan vrijwel altijd beter dan terugleveren");
    }

    // ---- Vast tarief ------------------------------------------------------

    /// <summary>
    /// Met een vast tarief is elk uur even duur. Dan valt er niets te verschuiven met bijkopen,
    /// maar eigen zon opslaan loont nog steeds: die haal je later uit de batterij in plaats van
    /// hem voor de terugleververgoeding weg te geven.
    /// </summary>
    [Fact]
    public void Bij_een_vast_tarief_telt_alleen_de_zon()
    {
        var plan = BatterijPlanner.Build(Input(
            prijzen: Prijzen(0.05m, 0.05m, 0.90m, 0.90m),
            zon: Zon(1000, 1000, 0, 0),
            pvPiek: 4,
            verbruikPerUur: 1,
            dynamisch: false,
            horizon: 4));

        Assert.Equal(0, plan.UitNetKwh);
        Assert.True(plan.UitZonKwh > 0);
    }

    // ---- De boekhouding ---------------------------------------------------

    [Fact]
    public void De_besparing_is_het_verschil_tussen_de_twee_bedragen()
    {
        var plan = BatterijPlanner.Build(Input(
            prijzen: Prijzen(0.05m, 0.05m, 0.60m, 0.60m),
            horizon: 4));

        Assert.Equal(plan.KostenZonderPlanEur - plan.KostenMetPlanEur, plan.BesparingEur);
        Assert.True(plan.BesparingEur > 0);
    }

    /// <summary>
    /// Er komt nooit meer uit dan erin ging, en door het rendement komt er ook echt minder uit.
    /// Zonder deze grens zou een plan energie uit het niets laten komen.
    /// </summary>
    [Fact]
    public void Er_komt_minder_uit_dan_erin_gaat()
    {
        var plan = BatterijPlanner.Build(Input(
            prijzen: Prijzen(0.02m, 0.02m, 0.90m, 0.90m),
            verbruikPerUur: 2,
            horizon: 4));

        var erin = plan.UitZonKwh + plan.UitNetKwh;
        Assert.True(erin > 0);
        Assert.True(plan.OntladenKwh < erin, "het rendement hoort ervan af te gaan");
        Assert.True(plan.OntladenKwh > erin * 0.8);
    }

    /// <summary>De planner levert nooit meer dan het huis dat uur nodig heeft.</summary>
    [Fact]
    public void Levert_nooit_meer_dan_het_huis_gebruikt()
    {
        var plan = BatterijPlanner.Build(Input(
            prijzen: Prijzen(0.02m, 0.02m, 0.90m, 0.90m),
            vermogen: 10,
            verbruikPerUur: 1,
            horizon: 4));

        Assert.All(plan.Uren, u => Assert.True(u.OntladenKwh <= 1 + 0.001));
    }

    // ---- Onvolledige gegevens ---------------------------------------------

    [Fact]
    public void Zonder_prijzen_valt_hij_terug_op_het_vaste_tarief_en_doet_niets_geks()
    {
        var plan = BatterijPlanner.Build(Input(prijzen: [], horizon: 6));

        Assert.Equal(0, plan.UitNetKwh);
        Assert.Equal(0m, plan.BesparingEur);
    }

    [Fact]
    public void Een_horizon_van_nul_uur_geeft_een_leeg_plan()
    {
        var plan = BatterijPlanner.Build(Input(prijzen: Prijzen(0.05m, 0.50m), horizon: 0));

        Assert.Empty(plan.Uren);
        Assert.Contains("vooruit", plan.Uitleg);
    }

    /// <summary>
    /// Een niet-rond beginmoment mag het plan niet slopen. Precies deze fout kostte de laadplanner
    /// in november zijn werking: een restje van een microseconde en geen enkel uur vond zijn prijs.
    /// </summary>
    [Fact]
    public void Een_rommelig_beginmoment_vindt_nog_steeds_de_prijzen()
    {
        var rommelig = Input(prijzen: Prijzen(0.05m, 0.05m, 0.60m, 0.60m), horizon: 4) with
        {
            NowUtc = Nu.AddTicks(942),
        };

        var plan = BatterijPlanner.Build(rommelig);

        Assert.NotEmpty(plan.Uren);
        Assert.True(plan.BesparingEur > 0);
    }
}
