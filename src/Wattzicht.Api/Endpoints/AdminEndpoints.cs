using Microsoft.EntityFrameworkCore;
using Wattzicht.Api.Connectors;
using Wattzicht.Api.Data;
using Wattzicht.Api.Services;
using Wattzicht.Shared;

namespace Wattzicht.Api.Endpoints;

/// <summary>
/// Beheerpaneel van Wattzicht zelf: de hele keten installateur → huishouden → apparaat.
///
/// Een installateur ziet alleen zijn eigen klanten, en dat hoort zo. De beheerder moet er juist
/// dwars doorheen kunnen kijken: wie heeft welke klanten, leveren hun apparaten nog data, en wat
/// levert dat per maand op. Daarom staat bij elke vraag hier <c>IgnoreQueryFilters</c>: de
/// tenantscheiding uit <see cref="AppDbContext"/> blijft overal elders gewoon staan, en je ziet per
/// regel dat hier bewust buiten die grens gekeken wordt.
/// </summary>
public static class AdminEndpoints
{
    /// <summary>Hoeveel regels het toegangslogboek standaard teruggeeft.</summary>
    private const int LogLimiet = 100;

    /// <summary>Een apparaat dat een etmaal niets leverde noemen we stil; de pollworker draait elke 5 minuten.</summary>
    private static readonly TimeSpan StilNa = TimeSpan.FromHours(24);

    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/admin")
            .RequireAuthorization(AuthPolicies.Admin)
            .WithTags("Beheer");

        group.MapGet("/overview", OverviewAsync)
            .WithSummary("Cijfers over alle installateurs samen, plus per installateur.")
            .Produces<AdminOverviewDto>();

        group.MapGet("/status", StatusAsync)
            .WithSummary("Draait elke achtergrondtaak nog, doen de koppelingen het, gaat de post eruit.")
            .Produces<SysteemstatusDto>();

        group.MapGet("/installers", InstallersAsync)
            .WithSummary("Alle installateurs met hun aantallen klanten, apparaten en omzet.")
            .Produces<List<AdminInstallerDto>>();

        group.MapGet("/households", HouseholdsAsync)
            .WithSummary("Alle huishoudens over alle installateurs heen; filter op installateur of zoekterm.")
            .Produces<List<AdminHouseholdDto>>();

        group.MapGet("/households/{id:guid}", HouseholdDetailAsync)
            .WithSummary("Eén huishouden: wie het is, hoe je hem bereikt, wat er hangt en wat er misgaat.")
            .Produces<AdminHouseholdDetailDto>()
            .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/households/{id:guid}/refresh", RefreshAsync)
            .WithSummary("Leest alle apparaten van dit huishouden nu opnieuw uit (max. 1x per minuut).")
            .Produces<InstallerActionResult>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status429TooManyRequests);

        group.MapPost("/installers/{id:guid}/approval", ApprovalAsync)
            .WithSummary("Keurt een aangemelde installateur goed, of trekt die goedkeuring in.")
            .Produces<AdminInstallerDto>()
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/leads", LeadsAsync)
            .WithSummary("Demo-aanvragen van de website, nieuwste eerst.")
            .Produces<List<AdminLeadDto>>();

        group.MapGet("/failed-imports", OnleesbaarAsync)
            .WithSummary("Documenten waar het inlezen niets uit haalde, nieuwste eerst.")
            .Produces<List<AdminOnleesbaarDto>>();

        group.MapGet("/households/{id:guid}/enphase-diagnose", EnphaseDiagnoseAsync)
            .WithSummary("Welke Enphase-adressen het abonnement van deze woning vrijgeeft.")
            .Produces<List<string>>()
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/access-log", AccessLogAsync)
            .WithSummary("Wie keek er bij wie mee: de laatste handelingen van installateurs bij klanten.")
            .Produces<List<AdminAccessLogDto>>();

        return app;
    }

    private static async Task<IResult> StatusAsync(Systeemstatus status, CancellationToken ct) =>
        Results.Ok(await status.LeesAsync(ct));

    private static async Task<IResult> OverviewAsync(
        AppDbContext db, IConfiguration config, ConnectorRegistry registry, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var installateurs = await LaadInstallateursAsync(db, config, now, ct);

        var huishoudens = await db.Households.IgnoreQueryFilters().CountAsync(ct);
        var metToegang = await db.Households.IgnoreQueryFilters().CountAsync(h => h.InstallerAccessGranted, ct);
        var apparaten = await db.Devices.IgnoreQueryFilters().CountAsync(ct);
        var metProbleem = await db.Devices.IgnoreQueryFilters().CountAsync(d => d.LastError != null, ct);
        var stil = await db.Devices.IgnoreQueryFilters()
            .CountAsync(d => d.LastSeenAt == null || d.LastSeenAt < now - StilNa, ct);
        var meldingen = await db.Alerts.IgnoreQueryFilters().CountAsync(a => a.ResolvedAt == null, ct);

        // De trechter. Aanmelden is niet hetzelfde als werken: een huishouden zonder apparaat heeft een
        // account en verder niets, en dat is precies de groep waar iemand voor gebeld moet worden.
        var zonderApparaat = await db.Households.IgnoreQueryFilters().CountAsync(h => !h.Devices.Any(), ct);
        var metDataVandaag = await db.Households.IgnoreQueryFilters()
            .CountAsync(h => h.Devices.Any(d => d.LastSeenAt != null && d.LastSeenAt > now - StilNa), ct);
        var nieuw7 = await db.Households.IgnoreQueryFilters().CountAsync(h => h.CreatedAt > now.AddDays(-7), ct);
        var nieuw30 = await db.Households.IgnoreQueryFilters().CountAsync(h => h.CreatedAt > now.AddDays(-30), ct);
        var leads = await db.Leads.IgnoreQueryFilters().CountAsync(ct);

        // Hoeveel mensen de app echt op hun telefoon hebben. Eén rij per installatie: opnieuw
        // installeren geeft een nieuw token, en iemand met telefoon en tablet staat er twee keer.
        var appAndroid = await db.PushDevices.IgnoreQueryFilters().CountAsync(d => d.Platform == "android", ct);
        var appIos = await db.PushDevices.IgnoreQueryFilters().CountAsync(d => d.Platform == "ios", ct);
        var accounts = await db.Users.IgnoreQueryFilters().CountAsync(ct);
        // De woning-zonder-installateur telt hier niet mee. Die staat met opzet niet goedgekeurd,
        // zodat niemand "wattzicht" als code kan invullen, maar hij hoort niet in een rij waar
        // iemand iets mee moet: dan went die 1 en mis je de aanmelding die er wel toe doet.
        var openAanmeldingen = await db.Installers.IgnoreQueryFilters()
            .CountAsync(i => i.ApprovedAt == null && i.Id != SysteemInstallateur.Id, ct);

        var planViaInstallateur = await db.Households.IgnoreQueryFilters()
            .CountAsync(h => h.Plan == Plans.ViaInstaller, ct);
        var planMaand = await db.Households.IgnoreQueryFilters().CountAsync(h => h.Plan == Plans.Monthly, ct);
        var planJaar = await db.Households.IgnoreQueryFilters().CountAsync(h => h.Plan == Plans.Yearly, ct);

        var merken = await MerkenAsync(db, registry, ct);

        var tarief = Billing.PrijsUitConfig(config);
        var gratis = Billing.GratisUitConfig(config);

        return Results.Ok(new AdminOverviewDto(
            installateurs.Count, huishoudens, metToegang, apparaten, metProbleem, stil, meldingen,
            tarief,
            // Niet huishoudens maal tarief: de eerste vijftig per installateur zijn gratis en een klant
            // telt pas als hij een apparaat gekoppeld heeft. Anders staat er omzet op het dashboard die
            // niemand kan factureren.
            installateurs.Sum(i => i.MonthlyRevenueEur),
            installateurs,
            gratis,
            installateurs.Sum(i => i.ActiveHouseholds),
            installateurs.Sum(i => i.BillableHouseholds),
            zonderApparaat,
            metDataVandaag,
            nieuw7,
            nieuw30,
            leads,
            merken,
            openAanmeldingen,
            accounts,
            appAndroid + appIos,
            appAndroid,
            appIos,
            planViaInstallateur,
            planMaand,
            planJaar));
    }

    /// <summary>
    /// Welke merken hangen er echt bij klanten. Dit bepaalt welke koppeling als volgende gebouwd moet
    /// worden: een merk met apparaten die allemaal falen is dringender dan een merk dat nog nergens hangt.
    /// </summary>
    private static async Task<List<AdminBrandDto>> MerkenAsync(
        AppDbContext db, ConnectorRegistry registry, CancellationToken ct)
    {
        var rijen = await db.Devices.IgnoreQueryFilters()
            .GroupBy(d => d.Brand)
            .Select(g => new
            {
                Brand = g.Key,
                Devices = g.Count(),
                WithProblem = g.Count(d => d.LastError != null),
                Households = g.Select(d => d.HouseholdId).Distinct().Count(),
            })
            .ToListAsync(ct);

        return rijen
            .OrderByDescending(r => r.Devices)
            .Select(r => new AdminBrandDto(
                r.Brand.ToString(), r.Devices, r.WithProblem, r.Households, registry.IsSupported(r.Brand)))
            .ToList();
    }

    /// <summary>
    /// Goedkeuren of weer intrekken. Zolang een installateur niet is goedgekeurd werkt zijn code niet
    /// bij het aanmelden van bewoners; intrekken sluit die deur weer zonder zijn gegevens te wissen.
    /// </summary>
    private static async Task<IResult> ApprovalAsync(
        Guid id,
        AdminApprovalRequest request,
        AppDbContext db,
        IConfiguration config,
        TimeProvider clock,
        CancellationToken ct)
    {
        var installer = await db.Installers.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.Id == id, ct);
        if (installer is null) return Results.NotFound(new { message = "Installateur niet gevonden." });

        installer.ApprovedAt = request.Approved ? installer.ApprovedAt ?? clock.GetUtcNow() : null;
        await db.SaveChangesAsync(ct);

        var alle = await LaadInstallateursAsync(db, config, clock.GetUtcNow(), ct);
        return Results.Ok(alle.First(i => i.Id == id));
    }

    private static async Task<IResult> LeadsAsync(AppDbContext db, CancellationToken ct)
    {
        var rijen = await db.Leads.IgnoreQueryFilters()
            .OrderByDescending(l => l.CreatedAt)
            .Select(l => new
            {
                l.Id, l.Name, l.Company, l.Email, l.Phone, l.CustomerCount, l.Source, l.CreatedAt,
                // Is dit al een klant? Dan hoeft er niet meer gebeld te worden voor een demo.
                IsCustomer = db.Users.IgnoreQueryFilters().Any(u => u.Email == l.Email),
            })
            .ToListAsync(ct);

        return Results.Ok(rijen
            .Select(r => new AdminLeadDto(
                r.Id, r.Name, r.Company, r.Email, r.Phone, r.CustomerCount, r.Source, r.CreatedAt, r.IsCustomer))
            .ToList());
    }

    /// <summary>
    /// Documenten waar het inlezen niets uit haalde.
    ///
    /// Hier staat geen naam en geen adres bij, en dat is met opzet: om een formaat toe te voegen
    /// hoef je niet te weten van wie de nota is. De tekst zelf kan er wel een bevatten, dus deze
    /// lijst gaat dertig dagen mee en daarna is hij weg.
    /// </summary>
    private static async Task<IResult> OnleesbaarAsync(AppDbContext db, CancellationToken ct)
    {
        var rijen = await db.FailedImports.IgnoreQueryFilters()
            .OrderByDescending(x => x.CreatedAt)
            .Take(100)
            .Select(x => new AdminOnleesbaarDto(x.Id, x.FileName, x.Text, x.CreatedAt, x.ExpiresAt))
            .ToListAsync(ct);

        return Results.Ok(rijen);
    }

    private static async Task<IResult> InstallersAsync(AppDbContext db, IConfiguration config, TimeProvider clock, CancellationToken ct) =>
        Results.Ok(await LaadInstallateursAsync(db, config, clock.GetUtcNow(), ct));

    private static async Task<List<AdminInstallerDto>> LaadInstallateursAsync(
        AppDbContext db, IConfiguration config, DateTimeOffset now, CancellationToken ct)
    {
        var tarief = Billing.PrijsUitConfig(config);

        // Eén vraag voor alle installateurs: met een telling per installateur erbij blijft dit ook
        // bij honderden installateurs één rondje naar de database.
        var rijen = await db.Installers.IgnoreQueryFilters()
            .Where(i => i.Id != SysteemInstallateur.Id)
            // Openstaande aanmeldingen eerst: daar moet iemand iets mee.
            .OrderBy(i => i.ApprovedAt != null).ThenBy(i => i.Name)
            .Select(i => new
            {
                i.Id,
                i.Name,
                i.Slug,
                i.CreatedAt,
                i.ApprovedAt,
                i.ContactPerson,
                i.City,
                i.Phone,
                i.ContactEmail,
                i.CustomerCount,
                Huishoudens = i.Households.Count,
                MetToegang = i.Households.Count(h => h.InstallerAccessGranted),
                Apparaten = i.Households.SelectMany(h => h.Devices).Count(),
                MetProbleem = i.Households.SelectMany(h => h.Devices).Count(d => d.LastError != null),
                LaatsteData = i.Households.SelectMany(h => h.Devices).Max(d => (DateTimeOffset?)d.LastSeenAt),
                // Actief = minstens een gekoppeld apparaat. Zo staat het ook op de installateurspagina.
                Actief = i.Households.Count(h => h.Devices.Any()),
                ZonderApparaat = i.Households.Count(h => !h.Devices.Any()),
                Nieuw30 = i.Households.Count(h => h.CreatedAt > now.AddDays(-30))
            })
            .ToListAsync(ct);

        var gratis = Billing.GratisUitConfig(config);

        return rijen.Select(r =>
        {
            var facturabel = Billing.Facturabel(r.Actief, gratis);
            return new AdminInstallerDto(
                r.Id, r.Name, r.Slug, r.Huishoudens, r.MetToegang, r.Apparaten, r.MetProbleem,
                r.LaatsteData, Billing.PerMaand(r.Actief, gratis, tarief), r.CreatedAt,
                r.Actief, facturabel, r.ZonderApparaat, r.Nieuw30,
                r.ApprovedAt, r.ContactPerson, r.City, r.Phone, r.ContactEmail, r.CustomerCount);
        }).ToList();
    }

    /// <summary>
    /// Wat dit Enphase-abonnement werkelijk vrijgeeft, voor één woning.
    ///
    /// Dezelfde vraag die een bewoner via zijn eigen woning kan stellen, maar dan vanaf de
    /// beheerkant. Nodig omdat het antwoord bepaalt of we geld moeten uitgeven: het gratis
    /// Watt-plan weigert de dagreeks (401 op energy_lifetime), en dan blijft de geschiedenis van een
    /// huis leeg tot de bewoner met de hand een CSV exporteert. Geeft een van de andere adressen wél
    /// antwoord, dan bouwen we de historie dááruit op en is een betaald plan niet nodig.
    ///
    /// Vier aanroepen bij Enphase, dus bewust iets wat je één keer stelt en niet in een ronde zet.
    /// </summary>
    private static async Task<IResult> EnphaseDiagnoseAsync(
        Guid id, AppDbContext db, ConnectorRegistry registry, CredentialProtector protector, CancellationToken ct)
    {
        var apparaat = await db.Devices.IgnoreQueryFilters()
            .FirstOrDefaultAsync(d => d.HouseholdId == id && d.Brand == DeviceBrand.Enphase, ct);
        if (apparaat is null) return Results.NotFound(new { melding = "Deze woning heeft geen Enphase." });

        if (registry.Get(DeviceBrand.Enphase) is not EnphaseConnector enphase)
            return Results.Ok(new[] { "Enphase staat op deze server niet ingesteld" });

        var credentials = new DeviceCredentials(protector.Unprotect(apparaat.EncryptedCredentials));
        var uit = await enphase.DiagnoseAsync(apparaat, credentials, ct);
        if (credentials.Changed)
        {
            apparaat.EncryptedCredentials = protector.Protect(credentials.ToDictionary());
            await db.SaveChangesAsync(ct);
        }

        return Results.Ok(uit.Select(r => $"{r.Adres}: {r.Status}").ToList());
    }

    private static async Task<IResult> HouseholdsAsync(
        AppDbContext db, TimeProvider clock, CancellationToken ct, Guid? installerId = null, string? search = null)
    {
        var query = db.Households.IgnoreQueryFilters().AsQueryable();
        if (installerId is { } id && id != Guid.Empty)
        {
            query = query.Where(h => h.InstallerId == id);
        }

        var term = search?.Trim();
        if (!string.IsNullOrEmpty(term))
        {
            // Zoeken op naam of plaats; hoofdletterongevoelig, want niemand typt een plaatsnaam precies over.
            query = query.Where(h =>
                EF.Functions.ILike(h.Name, $"%{term}%")
                || (h.City != null && EF.Functions.ILike(h.City, $"%{term}%")));
        }

        var rijen = await query
            .OrderBy(h => h.Installer.Name).ThenBy(h => h.Name)
            .Select(h => new AdminHouseholdDto(
                h.Id,
                h.Name,
                h.City,
                h.InstallerId,
                h.Installer.Name,
                h.Devices.Count,
                h.Devices.Count(d => d.LastError != null),
                h.Devices.SelectMany(d => d.Alerts).Count(a => a.ResolvedAt == null),
                h.Devices.Max(d => (DateTimeOffset?)d.LastSeenAt),
                h.InstallerAccessGranted,
                h.CreatedAt))
            .ToListAsync(ct);

        return Results.Ok(rijen);
    }

    /// <summary>Intern zodat de test de tenantgrens kan vastleggen; de route zelf blijft achter de Admin-policy.</summary>
    internal static async Task<IResult> HouseholdDetailAsync(
        Guid id, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var huis = await db.Households.IgnoreQueryFilters()
            .Where(h => h.Id == id)
            .Select(h => new
            {
                h.Id, h.Name, h.City, h.PostalCode, h.Taal, h.CreatedAt, h.InstallerAccessGranted, h.Plan,
                h.InstallerId,
                InstallerName = h.Installer.Name,
                InstallerEmail = h.Installer.ContactEmail,
                InstallerPhone = h.Installer.Phone,
            })
            .FirstOrDefaultAsync(ct);
        if (huis is null) return Results.NotFound();

        var bewoners = await db.Users.IgnoreQueryFilters()
            .Where(u => u.HouseholdId == id)
            .OrderBy(u => u.CreatedAt)
            .Select(u => new AdminBewonerDto(u.Email, u.Role.ToString(), u.EmailVerifiedAt != null, u.CreatedAt))
            .ToListAsync(ct);

        var apparaten = await db.Devices.IgnoreQueryFilters()
            .Where(d => d.HouseholdId == id)
            .OrderBy(d => d.Type).ThenBy(d => d.Name)
            .Select(d => new AdminApparaatDto(
                d.Id, d.Type.ToString(), d.Brand.ToString(), d.Name, d.ExternalId,
                d.LastSeenAt, d.LastError, d.SturenToegestaan))
            .ToListAsync(ct);

        var meldingen = await db.Alerts.IgnoreQueryFilters()
            .Where(a => a.Device.HouseholdId == id && a.ResolvedAt == null)
            .OrderByDescending(a => a.Since)
            .Select(a => new AdminMeldingDto(a.Type.ToString(), a.Message, a.Device.Name, a.Since))
            .ToListAsync(ct);

        // Hoeveel metingen er in het laatste etmaal binnenkwamen zegt meer dan "ooit gezien": een
        // apparaat dat vanmorgen nog leverde en sindsdien stilviel, zie je alleen aan dit getal.
        var sinds = clock.GetUtcNow() - TimeSpan.FromHours(24);
        var metingen = await db.Readings.IgnoreQueryFilters()
            .CountAsync(r => r.Device.HouseholdId == id && r.Timestamp >= sinds, ct);

        return Results.Ok(new AdminHouseholdDetailDto(
            huis.Id, huis.Name, huis.City, huis.PostalCode, huis.Taal, huis.CreatedAt,
            huis.InstallerAccessGranted, huis.InstallerId, huis.InstallerName, huis.InstallerEmail,
            huis.InstallerPhone, huis.Plan, bewoners, apparaten, meldingen,
            apparaten.Count == 0 ? null : apparaten.Max(a => a.LastSeen), metingen));
    }

    /// <summary>Eén "nu uitlezen" per huishouden per minuut: merk-API's hebben limieten.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, DateTimeOffset> LaatsteRefresh = new();

    private static async Task<IResult> RefreshAsync(
        Guid id, AppDbContext db, PollingWorker poller, TimeProvider clock, CancellationToken ct)
    {
        if (!await db.Households.IgnoreQueryFilters().AnyAsync(h => h.Id == id, ct))
        {
            return Results.NotFound();
        }

        var now = clock.GetUtcNow();
        var claimed = false;
        LaatsteRefresh.AddOrUpdate(
            id,
            _ => { claimed = true; return now; },
            (_, last) =>
            {
                if (now - last < TimeSpan.FromMinutes(1)) return last;
                claimed = true;
                return now;
            });
        if (!claimed)
        {
            return Results.Json(new InstallerActionResult(false, "Net al uitgelezen. Probeer het over een minuut opnieuw."),
                statusCode: StatusCodes.Status429TooManyRequests);
        }

        // Eigen time-out i.p.v. die van het request: ook als de browser afhaakt, worden de metingen bewaard.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var (ok, fail) = await poller.PollHouseholdAsync(id, timeout.Token);
        var bericht = fail == 0
            ? $"Opnieuw uitgelezen: {ok} apparaat/apparaten ok."
            : $"Opnieuw uitgelezen: {ok} ok, {fail} mislukt. Zie de foutmelding bij het apparaat.";
        return Results.Ok(new InstallerActionResult(fail == 0, bericht));
    }

    private static async Task<IResult> AccessLogAsync(AppDbContext db, CancellationToken ct, int limit = LogLimiet)
    {
        var aantal = Math.Clamp(limit, 1, 500);

        // De namen erbij: een logboek met alleen id's leest niemand, en dit is juist het overzicht
        // waarmee je een klant kunt uitleggen wie er bij zijn gegevens is geweest.
        var rijen = await db.InstallerAccessLogs.IgnoreQueryFilters()
            .OrderByDescending(l => l.At)
            .Take(aantal)
            .Select(l => new
            {
                l.At,
                l.Action,
                HouseholdName = l.Household.Name,
                InstallerName = db.Installers.IgnoreQueryFilters()
                    .Where(i => i.Id == l.InstallerId).Select(i => i.Name).FirstOrDefault()
            })
            .ToListAsync(ct);

        return Results.Ok(rijen
            .Select(r => new AdminAccessLogDto(r.At, r.InstallerName ?? "onbekend", r.HouseholdName, r.Action))
            .ToList());
    }

}
