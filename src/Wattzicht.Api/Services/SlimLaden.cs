using Microsoft.EntityFrameworkCore;
using Wattzicht.Api.Connectors;
using Wattzicht.Api.Data;
using Wattzicht.Shared;

namespace Wattzicht.Api.Services;

/// <summary>Wat slim laden op dit moment met de paal wil.</summary>
public enum LaadBesluit
{
    /// <summary>Niets sturen; de paal staat zoals hij moet staan.</summary>
    Niets = 0,
    Pauzeer = 1,
    Hervat = 2,
}

/// <summary>De stand van zaken waar een besluit op rust.</summary>
/// <param name="Nu">Nu.</param>
/// <param name="KlaarOm">Het eerstvolgende moment waarop de auto klaar moet zijn.</param>
/// <param name="VorigeKlaarOm">Het vorige zo'n moment; alles daarna hoort bij deze beurt.</param>
/// <param name="DoelKwh">Hoeveel erin moet.</param>
/// <param name="GeladenKwh">Hoeveel er sinds <paramref name="VorigeKlaarOm"/> in ging.</param>
/// <param name="Laadt">Trekt de paal nu stroom, volgens een verse meting.</param>
/// <param name="GepauzeerdSinds">Wanneer wij hem pauzeerden; <c>null</c> als wij dat niet deden.</param>
/// <param name="LaatsteOpdracht">Wanneer wij voor het laatst iets stuurden.</param>
/// <param name="OverslaanTot">De bewoner drukte zelf op Nu laden; tot dan blijven we eraf.</param>
/// <param name="LaadKw">Het vermogen van de paal.</param>
public sealed record LaadStand(
    DateTimeOffset Nu,
    DateTimeOffset KlaarOm,
    DateTimeOffset VorigeKlaarOm,
    double DoelKwh,
    double GeladenKwh,
    bool Laadt,
    DateTimeOffset? GepauzeerdSinds,
    DateTimeOffset? LaatsteOpdracht,
    DateTimeOffset? OverslaanTot,
    double LaadKw);

/// <summary>
/// Slim laden: de paal zelf laten wachten op zon of goedkope stroom.
///
/// Dit verandert iets in het huis van iemand anders terwijl hij er niet bij is, dus de regels zijn streng:
/// <list type="bullet">
/// <item>het staat uit tot de bewoner het zelf aanzet, los van de toestemming voor de knoppen;</item>
/// <item>we hervatten alleen wat wij zelf pauzeerden, dus een paal gaat door ons nooit onverwacht laden;</item>
/// <item>bij twijfel laden we: geen prijzen, geen verse meting of te weinig tijd betekent niet pauzeren;</item>
/// <item>op het afgesproken tijdstip laten we altijd los, ook als er onderweg iets misging;</item>
/// <item>drukt de bewoner zelf op Nu laden, dan wint hij.</item>
/// </list>
/// Een auto die 's ochtends leeg staat kost iemand zijn dag; een uur te duur geladen kost hem een kwartje.
/// </summary>
public static class SlimLaden
{
    /// <summary>Zoveel speling houden we over tussen klaar zijn en vertrekken.</summary>
    public static readonly TimeSpan Marge = TimeSpan.FromHours(1);

    /// <summary>Tussen twee opdrachten zit minstens dit; auto's houden niet van een paal die aan en uit gaat.</summary>
    public static readonly TimeSpan MinimumTussenOpdrachten = TimeSpan.FromMinutes(15);

    /// <summary>Scheelt wachten minder dan dit, dan is het het pauzeren niet waard.</summary>
    public const decimal MinimumVoordeelEur = 0.15m;

    public static LaadBesluit Beslis(LaadStand s, Func<double, ChargePlanner.Plan> plan)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(plan);

        var gepauzeerd = s.GepauzeerdSinds is not null;

        // Loslaten gaat voor alles, en wacht ook niet op de tussenpoos.
        if (gepauzeerd && s.GepauzeerdSinds <= s.VorigeKlaarOm) return LaadBesluit.Hervat;
        if (s.OverslaanTot is { } tot && s.Nu < tot) return gepauzeerd ? LaadBesluit.Hervat : LaadBesluit.Niets;

        var rest = s.DoelKwh - s.GeladenKwh;
        if (rest <= 0.1)
        {
            // Het afgesproken aantal zit erin. Meer laden doen we niet voor hem in dure uren.
            return !gepauzeerd && s.Laadt && MagOpdracht(s) ? LaadBesluit.Pauzeer : LaadBesluit.Niets;
        }

        var urenNodig = rest / Math.Max(1.0, s.LaadKw);
        var krap = s.Nu + TimeSpan.FromHours(urenNodig) + Marge >= s.KlaarOm;
        if (krap) return gepauzeerd ? LaadBesluit.Hervat : LaadBesluit.Niets;

        var p = plan(rest);
        var heeftZin = p.Feasible && p.SavingEur >= MinimumVoordeelEur;
        var nuInPlan = p.Slots.Any(slot => slot.StartUtc <= s.Nu && s.Nu < slot.StartUtc.AddHours(1));

        if (!heeftZin || nuInPlan) return gepauzeerd && MagOpdracht(s) ? LaadBesluit.Hervat : LaadBesluit.Niets;
        return !gepauzeerd && s.Laadt && MagOpdracht(s) ? LaadBesluit.Pauzeer : LaadBesluit.Niets;
    }

    private static bool MagOpdracht(LaadStand s) =>
        s.LaatsteOpdracht is not { } laatst || s.Nu - laatst >= MinimumTussenOpdrachten;

    /// <summary>Het eerstvolgende en het vorige moment waarop de auto klaar moest zijn.</summary>
    public static (DateTimeOffset Vorige, DateTimeOffset Volgende) KlaarMomenten(DateTimeOffset nu, int minuutVanDag)
    {
        var vandaag = DutchTime.LocalDate(nu);
        DateTimeOffset Op(DateOnly dag)
        {
            // Via de lokale klok en niet door minuten bij middernacht op te tellen: op de dag dat de klok
            // verzet wordt staat zeven uur dan ook echt om zeven uur.
            var lokaal = dag.ToDateTime(TimeOnly.MinValue).AddMinutes(minuutVanDag);
            var schatting = DutchTime.StartOfLocalDayUtc(dag).AddMinutes(minuutVanDag);
            return schatting + (lokaal - DutchTime.ToLocal(schatting).DateTime);
        }

        var straks = Op(vandaag);
        return straks > nu ? (Op(vandaag.AddDays(-1)), straks) : (straks, Op(vandaag.AddDays(1)));
    }

    /// <summary>Hoeveel er tussen twee momenten geladen is, uit losse vermogensmetingen.</summary>
    public static double GeladenKwh(IReadOnlyList<(DateTimeOffset Tijd, double Watt)> metingen)
    {
        double kwh = 0;
        for (var i = 1; i < metingen.Count; i++)
        {
            var duur = metingen[i].Tijd - metingen[i - 1].Tijd;
            // Een gat in de metingen vullen we niet in; dan laden we liever iets te veel dan te weinig.
            if (duur <= TimeSpan.Zero || duur > TimeSpan.FromMinutes(20)) continue;
            kwh += (metingen[i].Watt + metingen[i - 1].Watt) / 2000 * duur.TotalHours;
        }

        return kwh;
    }
}

/// <summary>Kijkt elke vijf minuten bij de palen waar slim laden aan staat.</summary>
public sealed class SlimLadenWorker(
    IServiceScopeFactory scopeFactory,
    ConnectorRegistry registry,
    CredentialProtector protector,
    IPriceProvider prices,
    IWeatherProvider weather,
    TimeProvider clock,
    IConfiguration configuration,
    Taakhartslag hartslag,
    ILogger<SlimLadenWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    /// <summary>Een meting die ouder is zegt niets meer over of de auto nu laadt.</summary>
    public static readonly TimeSpan VerseMeting = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("SlimLaden:Enabled", true))
        {
            logger.LogInformation("Slim laden staat uit (SlimLaden:Enabled=false).");
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await RunAsync(stoppingToken);
                hartslag.Klaar("slimladen");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Slim laden: ronde mislukt");
                hartslag.Mislukt("slimladen", ex.Message);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal async Task RunAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Ook palen waar het net is uitgezet maar die wij nog op pauze hebben staan: die moeten losgelaten worden.
        var palen = await db.Devices.IgnoreQueryFilters()
            .Include(d => d.Household)
            .Where(d => d.Type == DeviceType.Charger && (d.SlimLaden || d.SlimLadenGepauzeerdAt != null))
            .ToListAsync(ct);

        foreach (var paal in palen)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await PaalAsync(paal, db, scope.ServiceProvider, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Slim laden lukte niet voor paal {Paal}", paal.Id);
            }
        }
    }

    private async Task PaalAsync(Device paal, AppDbContext db, IServiceProvider diensten, CancellationToken ct)
    {
        var connector = registry.Get(paal.Brand);
        if (connector is null || !connector.KanSturen) return;

        var nu = clock.GetUtcNow();
        var mag = paal is { SlimLaden: true, SturenToegestaan: true }
                  && await diensten.GetRequiredService<EntitlementService>().MagPlusFunctieAsync(paal.HouseholdId, ct);
        if (!mag)
        {
            if (paal.SlimLadenGepauzeerdAt is not null) await StuurAsync(paal, connector, LaadBesluit.Hervat, nu, db, ct);
            return;
        }

        var (vorige, volgende) = Services.SlimLaden.KlaarMomenten(nu, paal.SlimLadenKlaarOm);
        var metingen = (await db.Readings.IgnoreQueryFilters()
                .Where(r => r.DeviceId == paal.Id && r.Timestamp >= vorige)
                .OrderBy(r => r.Timestamp)
                .Select(r => new { r.Timestamp, r.ChargerPowerW })
                .ToListAsync(ct))
            .Select(r => (r.Timestamp, r.ChargerPowerW))
            .ToList();
        var laatste = metingen.Count > 0 ? metingen[^1] : default;
        var laadt = laatste.ChargerPowerW >= LaadsessieDetector.DrempelW && nu - laatste.Timestamp <= VerseMeting;

        var veertienDagen = nu.AddDays(-14);
        var hoogste = await db.Readings.IgnoreQueryFilters()
            .Where(r => r.DeviceId == paal.Id && r.Timestamp >= veertienDagen)
            .MaxAsync(r => (double?)r.ChargerPowerW, ct) ?? 0;
        // Weten we het vermogen nog niet, dan rekenen we met het laagste dat voorkomt. Dan begint hij te vroeg, niet te laat.
        var kw = hoogste >= 1000 ? hoogste / 1000 : 3.7;

        var stand = new LaadStand(
            nu, volgende, vorige, paal.SlimLadenKwh, Services.SlimLaden.GeladenKwh(metingen), laadt,
            paal.SlimLadenGepauzeerdAt, paal.SlimLadenOpdrachtAt, paal.SlimLadenOverslaanTot, kw);

        var invoer = await PlanInvoerAsync(paal, nu, volgende, kw, db, diensten, ct);
        var besluit = Services.SlimLaden.Beslis(stand, rest => ChargePlanner.Build(invoer with { NeededKwh = rest }));
        if (besluit != LaadBesluit.Niets) await StuurAsync(paal, connector, besluit, nu, db, ct);
    }

    private async Task<ChargePlanInput> PlanInvoerAsync(
        Device paal, DateTimeOffset nu, DateTimeOffset klaarOm, double kw, AppDbContext db, IServiceProvider diensten, CancellationToken ct)
    {
        var vandaag = DutchTime.LocalDate(nu);
        var woning = paal.Household;
        var tarief = await db.Tariffs.IgnoreQueryFilters()
            .Where(t => t.HouseholdId == woning.Id && t.ValidFrom <= vandaag)
            .OrderByDescending(t => t.ValidFrom)
            .FirstOrDefaultAsync(ct);
        var rates = tarief is null
            ? TariffRates.Default
            : new TariffRates(tarief.ImportPricePerKwh, tarief.ExportPricePerKwh, tarief.PublicChargingPricePerKwh, tarief.FeedInCostPerKwh);
        var heeftPanelen = await db.Devices.IgnoreQueryFilters()
            .AnyAsync(d => d.HouseholdId == woning.Id && d.Type == DeviceType.Inverter, ct);

        var uurprijzen = await prices.GetPricesAsync(vandaag, ct);
        var zon = heeftPanelen && woning is { Latitude: { } lat, Longitude: { } lon }
            ? await weather.HourlyForecastAsync(lat, lon, ct)
            : [];

        return new ChargePlanInput(
            nu, klaarOm, 0, kw, uurprijzen, zon,
            heeftPanelen ? woning.PvPeakKw ?? configuration.GetValue("Advice:PvPeakKw", 4.0) : 0,
            // Zonder uurprijzen is elk uur even duur, en dan valt er op prijs niets te kiezen.
            IsDynamic: (tarief?.IsDynamic ?? false) && uurprijzen.Count > 0,
            // Met saldering is teruggeleverde stroom evenveel waard als gekochte; dan wint de zon ook niets.
            SavingsCalculator.IsSalderingActive(vandaag) ? rates with { ExportPricePerKwh = rates.ImportPricePerKwh - rates.FeedInCostPerKwh }
                : rates with { ExportPricePerKwh = rates.ExportPricePerKwh - rates.FeedInCostPerKwh },
            configuration.GetValue("Advice:SurchargePerKwh", AdviceEngine.DefaultSurchargePerKwh));
    }

    private async Task StuurAsync(
        Device paal, IDeviceConnector connector, LaadBesluit besluit, DateTimeOffset nu, AppDbContext db, CancellationToken ct)
    {
        var fout = await VoerUitAsync(paal, connector, protector, besluit == LaadBesluit.Hervat ? Laadopdracht.Start : Laadopdracht.Pauze, ct);
        paal.SlimLadenOpdrachtAt = nu;
        paal.SlimLadenMelding = fout;

        // Alleen een aangenomen opdracht verandert de stand. Mislukt het hervatten, dan proberen we het de volgende
        // ronde opnieuw; mislukt het pauzeren, dan laadt de auto gewoon door en dat is de veilige kant.
        if (fout is null) paal.SlimLadenGepauzeerdAt = besluit == LaadBesluit.Pauzeer ? nu : null;
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Slim laden: {Besluit} voor paal {Paal}: {Uitkomst}", besluit, paal.Id, fout ?? "aangenomen");
    }

    /// <summary>Stuurt één opdracht en bewaart een vernieuwde sleutel. Geeft de foutmelding terug, of <c>null</c> als het lukte.</summary>
    internal static async Task<string?> VoerUitAsync(
        Device paal, IDeviceConnector connector, CredentialProtector protector, Laadopdracht opdracht, CancellationToken ct)
    {
        var credentials = new DeviceCredentials(protector.Unprotect(paal.EncryptedCredentials));
        try
        {
            await connector.StuurAsync(paal, credentials, opdracht, ct);
            return null;
        }
        catch (ConnectorException ex)
        {
            return ex.Message;
        }
        catch (HttpRequestException)
        {
            return "De laadpaal was even niet bereikbaar.";
        }
        finally
        {
            if (credentials.Changed) paal.EncryptedCredentials = protector.Protect(credentials.ToDictionary());
        }
    }
}
