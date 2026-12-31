using Wattzicht.Api.Services;

namespace Wattzicht.Api.Tests;

/// <summary>
/// Slim laden stuurt een echte laadpaal aan terwijl er niemand kijkt. Deze tests gaan vooral over wat er níet mag
/// gebeuren: een auto die 's ochtends leeg staat, een paal die uit zichzelf begint, en een paal die op pauze blijft
/// hangen.
/// </summary>
public sealed class SlimLadenTests
{
    private static readonly DateOnly Dag = new(2027, 3, 10);
    private static DateTimeOffset Om(int uur, int minuut = 0, int dagErbij = 0) =>
        DutchTime.StartOfLocalDayUtc(Dag.AddDays(dagErbij)).AddHours(uur).AddMinutes(minuut);

    /// <summary>Avond, auto hangt eraan en laadt, klaar om zeven uur de volgende ochtend.</summary>
    private static LaadStand Avond(
        int uur = 19, double geladen = 0, bool laadt = true, DateTimeOffset? gepauzeerd = null,
        DateTimeOffset? opdracht = null, DateTimeOffset? overslaan = null, double doel = 20, double kw = 11) =>
        new(Om(uur), Om(7, 0, 1), Om(7), doel, geladen, laadt, gepauzeerd, opdracht, overslaan, kw);

    /// <summary>Een plan dat de opgegeven uren kiest en zoveel scheelt.</summary>
    private static Func<double, ChargePlanner.Plan> Plan(decimal voordeel, params DateTimeOffset[] uren) => rest =>
        new ChargePlanner.Plan(uren.Select(u => new ChargePlanner.Slot(u, rest / uren.Length, 0, 1m)).ToList(),
            rest, 1m, 1m + voordeel, voordeel, 0, true, "");

    [Fact]
    public void Buiten_het_plan_wordt_een_ladende_auto_gepauzeerd()
    {
        Assert.Equal(LaadBesluit.Pauzeer, SlimLaden.Beslis(Avond(), Plan(1m, Om(2, 0, 1), Om(3, 0, 1))));
    }

    [Fact]
    public void Een_auto_die_niet_laadt_krijgt_geen_opdracht()
    {
        Assert.Equal(LaadBesluit.Niets, SlimLaden.Beslis(Avond(laadt: false), Plan(1m, Om(2, 0, 1))));
    }

    [Fact]
    public void In_het_gekozen_uur_gaat_hij_weer_aan()
    {
        var stand = Avond(gepauzeerd: Om(19), opdracht: Om(19)) with { Nu = Om(2, 5, 1), Laadt = false };
        Assert.Equal(LaadBesluit.Hervat, SlimLaden.Beslis(stand, Plan(1m, Om(2, 0, 1), Om(3, 0, 1))));
    }

    [Fact]
    public void We_hervatten_nooit_wat_we_niet_zelf_pauzeerden()
    {
        // De bewoner pauzeerde hem in de app van het merk. In het goedkope uur blijven we eraf.
        var stand = Avond(laadt: false) with { Nu = Om(2, 5, 1) };
        Assert.Equal(LaadBesluit.Niets, SlimLaden.Beslis(stand, Plan(1m, Om(2, 0, 1))));
    }

    [Fact]
    public void Wordt_het_krap_dan_laden_ongeacht_de_prijs()
    {
        // 20 kWh op 3,7 kW duurt ruim vijf uur; met een uur speling moet hij om half een al bezig zijn.
        var stand = Avond(gepauzeerd: Om(19), opdracht: Om(19), kw: 3.7) with { Nu = Om(1, 0, 1), Laadt = false };
        Assert.Equal(LaadBesluit.Hervat, SlimLaden.Beslis(stand, Plan(5m, Om(5, 0, 1))));
        Assert.Equal(LaadBesluit.Niets, SlimLaden.Beslis(stand with { GepauzeerdSinds = null, Laadt = true }, Plan(5m, Om(5, 0, 1))));
    }

    [Fact]
    public void Scheelt_het_bijna_niets_dan_niet_pauzeren()
    {
        Assert.Equal(LaadBesluit.Niets, SlimLaden.Beslis(Avond(), Plan(0.05m, Om(2, 0, 1))));
    }

    [Fact]
    public void Een_plan_dat_niet_past_laat_de_auto_laden()
    {
        ChargePlanner.Plan Onhaalbaar(double rest) => new([], 0, 0, 0, 5m, 0, false, "");
        Assert.Equal(LaadBesluit.Niets, SlimLaden.Beslis(Avond(), Onhaalbaar));
        Assert.Equal(LaadBesluit.Hervat, SlimLaden.Beslis(Avond(gepauzeerd: Om(18), opdracht: Om(18), laadt: false), Onhaalbaar));
    }

    [Fact]
    public void Na_het_afgesproken_tijdstip_laten_we_altijd_los()
    {
        // Gepauzeerd gisteravond, en het is nu half acht: wat er ook in het plan staat, hij komt vrij.
        var stand = new LaadStand(Om(7, 30, 1), Om(7, 0, 2), Om(7, 0, 1), 20, 0, false, Om(23), Om(7, 25, 1), null, 11);
        Assert.Equal(LaadBesluit.Hervat, SlimLaden.Beslis(stand, Plan(5m, Om(3, 0, 2))));
    }

    [Fact]
    public void Drukt_de_bewoner_zelf_dan_blijven_we_eraf()
    {
        Assert.Equal(LaadBesluit.Niets, SlimLaden.Beslis(Avond(overslaan: Om(7, 0, 1)), Plan(5m, Om(3, 0, 1))));
        Assert.Equal(LaadBesluit.Hervat,
            SlimLaden.Beslis(Avond(overslaan: Om(7, 0, 1), gepauzeerd: Om(18), laadt: false), Plan(5m, Om(3, 0, 1))));
    }

    [Fact]
    public void Zit_het_afgesproken_aantal_erin_dan_stopt_hij()
    {
        Assert.Equal(LaadBesluit.Pauzeer, SlimLaden.Beslis(Avond(geladen: 20), Plan(1m, Om(19))));
        Assert.Equal(LaadBesluit.Niets, SlimLaden.Beslis(Avond(geladen: 20, laadt: false, gepauzeerd: Om(18)), Plan(1m, Om(19))));
    }

    [Fact]
    public void Niet_aan_en_uit_binnen_een_kwartier()
    {
        Assert.Equal(LaadBesluit.Niets, SlimLaden.Beslis(Avond(opdracht: Om(18, 50)), Plan(1m, Om(2, 0, 1))));
        Assert.Equal(LaadBesluit.Pauzeer, SlimLaden.Beslis(Avond(opdracht: Om(18, 40)), Plan(1m, Om(2, 0, 1))));
    }

    [Fact]
    public void Een_hele_nacht_met_de_echte_planner_is_op_tijd_klaar()
    {
        // Goedkoop tussen twee en vijf. Om de vijf minuten beslissen, met een nagespeelde paal van 11 kW.
        var prijzen = Enumerable.Range(0, 48)
            .Select(i => DutchTime.StartOfLocalDayUtc(Dag).AddHours(i))
            .Select(t => new HourPrice(t, DutchTime.LocalDate(t) > Dag && DutchTime.LocalHour(t) is >= 2 and < 5 ? 0.02m : 0.20m))
            .ToList();
        double geladen = 0;
        DateTimeOffset? gepauzeerd = null, opdracht = null;
        var aan = true;
        double duur = 0;
        for (var nu = Om(18); nu < Om(7, 0, 1); nu = nu.AddMinutes(5))
        {
            var stand = new LaadStand(nu, Om(7, 0, 1), Om(7), 20, geladen, aan, gepauzeerd, opdracht, null, 11);
            var besluit = SlimLaden.Beslis(stand, rest => ChargePlanner.Build(new ChargePlanInput(
                nu, Om(7, 0, 1), rest, 11, prijzen, [], 0, true, new TariffRates(0.3m, 0.05m))));
            if (besluit == LaadBesluit.Pauzeer) { aan = false; gepauzeerd = nu; opdracht = nu; }
            if (besluit == LaadBesluit.Hervat) { aan = true; gepauzeerd = null; opdracht = nu; }
            if (!aan) continue;
            geladen += 11.0 / 12;
            if (!(DutchTime.LocalDate(nu) > Dag && DutchTime.LocalHour(nu) is >= 2 and < 5)) duur += 11.0 / 12;
        }

        Assert.InRange(geladen, 19.5, 21.5);
        Assert.True(duur < 1.5, $"te veel in dure uren: {duur:0.0} kWh");
    }

    [Fact]
    public void Klaar_om_zeven_is_ook_zeven_uur_op_de_dag_dat_de_klok_vooruit_gaat()
    {
        // 28 maart 2027: om twee uur 's nachts gaat de klok een uur vooruit.
        var (vorige, volgende) = SlimLaden.KlaarMomenten(DutchTime.StartOfLocalDayUtc(new DateOnly(2027, 3, 27)).AddHours(20), 7 * 60);
        Assert.Equal(new TimeSpan(7, 0, 0), DutchTime.ToLocal(volgende).TimeOfDay);
        Assert.Equal(new TimeSpan(7, 0, 0), DutchTime.ToLocal(vorige).TimeOfDay);
        Assert.Equal(23, (volgende - vorige).TotalHours);
    }

    [Fact]
    public void Een_gat_in_de_metingen_telt_niet_als_geladen()
    {
        var t = Om(20);
        Assert.Equal(11.0 / 12, SlimLaden.GeladenKwh([(t, 11000), (t.AddMinutes(5), 11000)]), 3);
        Assert.Equal(0, SlimLaden.GeladenKwh([(t, 11000), (t.AddHours(2), 11000)]));
    }
}
