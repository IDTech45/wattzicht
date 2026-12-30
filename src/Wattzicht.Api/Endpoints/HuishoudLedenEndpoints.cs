using Microsoft.EntityFrameworkCore;
using Wattzicht.Api.Data;
using Wattzicht.Api.Services;
using Wattzicht.Shared;

namespace Wattzicht.Api.Endpoints;

/// <summary>
/// Meerdere mensen in één woning: leden bekijken, een huisgenoot uitnodigen met een code, met een code
/// deelnemen, iemand weghalen en zelf vertrekken. De regels staan in <see cref="HuishoudLeden"/>.
/// </summary>
public static class HuishoudLedenEndpoints
{
    private const string CodeWerktNiet = "Deze code werkt niet (meer). Controleer hem of vraag je huisgenoot om een nieuwe.";

    public static IEndpointRouteBuilder MapHuishoudLedenEndpoints(this IEndpointRouteBuilder app)
    {
        var groep = app.MapGroup(string.Empty)
            .RequireAuthorization(AuthPolicies.Resident)
            .WithTags("Huishouden");

        groep.MapGet("/household/members", LedenAsync)
            .WithSummary("Wie er in de woning zitten, en of jij de eigenaar bent.")
            .Produces<HuishoudenLedenDto>();

        groep.MapPost("/household/invites", UitnodigenAsync)
            .WithSummary("Maakt een code om een huisgenoot uit te nodigen. Een nieuwe code vervangt de vorige. Alleen de eigenaar.")
            .Produces<UitnodigingDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        // Tien per minuut per IP, net als inloggen: bij een code van acht tekens uit 31 is raden hiermee kansloos.
        groep.MapPost("/household/invites/accept", AccepterenAsync)
            .RequireRateLimiting(AuthEndpoints.InlogLimiet)
            .WithSummary("Neemt deel aan het huishouden van wie de code gaf. Geeft een nieuw token terug.")
            .Produces<AuthResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        groep.MapDelete("/household/members/{userId:guid}", LidVerwijderenAsync)
            .WithSummary("Haalt een huisgenoot uit de woning. Hij krijgt een eigen lege woning. Alleen de eigenaar.")
            .Produces(StatusCodes.Status204NoContent);

        groep.MapPost("/household/leave", VerlatenAsync)
            .WithSummary("Verlaat dit huishouden en begint met een eigen lege woning. Geeft een nieuw token terug.")
            .Produces<AuthResponse>()
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    internal static async Task<IResult> LedenAsync(HttpContext http, AppDbContext db, CancellationToken ct)
    {
        if (http.User.GetHouseholdId() is not { } woning) return Results.Forbid();
        var ik = http.User.GetUserId();

        var leden = await HuishoudLeden.LedenAsync(db, woning, ct);
        var eigenaar = HuishoudLeden.Eigenaar(leden);
        var lijst = leden
            .Select(u => new HuisgenootDto(u.Id, u.Email, u.Id == eigenaar?.Id, u.Id == ik, HuishoudLeden.Sinds(u)))
            .ToList();
        return Results.Ok(new HuishoudenLedenDto(lijst, eigenaar?.Id == ik));
    }

    internal static async Task<IResult> UitnodigenAsync(
        HttpContext http, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        if (http.User.GetHouseholdId() is not { } woning) return Results.Forbid();
        var ik = http.User.GetUserId();

        var leden = await HuishoudLeden.LedenAsync(db, woning, ct);
        if (HuishoudLeden.Eigenaar(leden)?.Id != ik)
        {
            return Probleem("Alleen de eigenaar van de woning kan iemand uitnodigen.", StatusCodes.Status403Forbidden);
        }

        // Een nieuwe code vervangt de vorige die nog niet is gebruikt: een code die ergens in een chat
        // staat moet je kunnen intrekken door er een nieuwe te vragen.
        var oud = await db.HouseholdInvites.Where(i => i.HouseholdId == woning && i.UsedAt == null).ToListAsync(ct);
        db.HouseholdInvites.RemoveRange(oud);

        var nu = clock.GetUtcNow();
        var code = HuishoudLeden.NieuweCode();
        db.HouseholdInvites.Add(new HouseholdInvite
        {
            Id = Guid.NewGuid(),
            HouseholdId = woning,
            CodeHash = HuishoudLeden.Hash(code),
            CreatedByUserId = ik,
            CreatedAt = nu,
            ExpiresAt = nu + HuishoudLeden.Geldigheid,
        });
        await db.SaveChangesAsync(ct);

        return Results.Ok(new UitnodigingDto(HuishoudLeden.Formatteer(code), nu + HuishoudLeden.Geldigheid));
    }

    internal static async Task<IResult> AccepterenAsync(
        UitnodigingAccepterenRequest request,
        HttpContext http, AppDbContext db, TimeProvider clock, TokenService tokens, SessieIntrekking intrekking,
        CancellationToken ct)
    {
        var nu = clock.GetUtcNow();
        var code = HuishoudLeden.Normaliseer(request.Code);
        if (code is null) return Probleem(CodeWerktNiet, StatusCodes.Status400BadRequest);

        var hash = HuishoudLeden.Hash(code);
        var uitnodiging = await db.HouseholdInvites
            .FirstOrDefaultAsync(i => i.CodeHash == hash && i.UsedAt == null && i.ExpiresAt > nu, ct);
        if (uitnodiging is null) return Probleem(CodeWerktNiet, StatusCodes.Status400BadRequest);

        var ikId = http.User.GetUserId();
        var gebruiker = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == ikId, ct);
        if (gebruiker is null) return Results.Unauthorized();

        var doel = await db.Households.IgnoreQueryFilters().Include(h => h.Installer)
            .FirstOrDefaultAsync(h => h.Id == uitnodiging.HouseholdId, ct);
        if (doel is null) return Probleem(CodeWerktNiet, StatusCodes.Status400BadRequest);

        if (gebruiker.HouseholdId == doel.Id)
        {
            return Probleem("Je zit al in dit huishouden.", StatusCodes.Status409Conflict);
        }

        // Je eigen woning wordt hierna weggehaald. Dat mag alleen als er niets in staat wat je zou
        // kwijtraken: geen andere mensen, geen echte apparaten, geen abonnement dat je zelf betaalt.
        var oud = gebruiker.HouseholdId;
        if (oud is { } oudId)
        {
            var oudeLeden = await HuishoudLeden.LedenAsync(db, oudId, ct);
            if (oudeLeden.Count > 1)
            {
                return Probleem("Er zitten nog anderen in je huidige huishouden. Verlaat dat eerst.",
                    StatusCodes.Status409Conflict);
            }

            var echteApparaten = await db.Devices.IgnoreQueryFilters()
                .AnyAsync(d => d.HouseholdId == oudId && d.Brand != DeviceBrand.Demo, ct);
            if (echteApparaten)
            {
                return Probleem("Je hebt in je eigen woning al apparaten gekoppeld. Haal die eerst weg, of gebruik die woning samen.",
                    StatusCodes.Status409Conflict);
            }

            var eigenAbonnement = await db.Subscriptions.IgnoreQueryFilters()
                .AnyAsync(s => s.HouseholdId == oudId && (s.Source == "apple" || s.Source == "google")
                               && s.Status == "active", ct);
            if (eigenAbonnement)
            {
                return Probleem("Je hebt een eigen Plus-abonnement in de store. Zeg dat eerst op, dan kun je deelnemen.",
                    StatusCodes.Status409Conflict);
            }
        }

        gebruiker.HouseholdId = doel.Id;
        gebruiker.HouseholdSince = nu;
        gebruiker.InstallerId = doel.InstallerId;
        // Het oude token noemt je oude woning; andere telefoons moeten opnieuw inloggen.
        gebruiker.TokenGeneration++;
        uitnodiging.UsedAt = nu;
        uitnodiging.UsedByUserId = gebruiker.Id;

        if (oud is { } vorige)
        {
            // Meldingen van deze telefoon horen nu bij de nieuwe woning. In de oude woning zat verder niemand.
            var telefoons = await db.PushDevices.IgnoreQueryFilters().Where(p => p.HouseholdId == vorige).ToListAsync(ct);
            foreach (var p in telefoons) p.HouseholdId = doel.Id;
        }

        await db.SaveChangesAsync(ct);
        // De generatie staat dertig seconden in het geheugen. Zonder dit weigert de server het nieuwe token en
        // blijft het oude nog een halve minuut werken.
        intrekking.Vergeten(gebruiker.Id);
        if (oud is { } leeg) await HuishoudenVerwijderen.UitvoerenAsync(db, leeg, ct);

        var (token, verloopt) = tokens.CreateToken(gebruiker);
        return Results.Ok(new AuthResponse(token, verloopt, HouseholdQueries.ToDto(doel),
            HouseholdQueries.ToDto(doel.Installer), gebruiker.Role));
    }

    internal static async Task<IResult> LidVerwijderenAsync(
        Guid userId, HttpContext http, AppDbContext db, TimeProvider clock, SessieIntrekking intrekking,
        CancellationToken ct)
    {
        if (http.User.GetHouseholdId() is not { } woning) return Results.Forbid();
        var ik = http.User.GetUserId();

        var leden = await HuishoudLeden.LedenAsync(db, woning, ct);
        if (HuishoudLeden.Eigenaar(leden)?.Id != ik)
        {
            return Probleem("Alleen de eigenaar van de woning kan iemand weghalen.", StatusCodes.Status403Forbidden);
        }

        if (userId == ik)
        {
            return Probleem("Je kunt jezelf niet weghalen. Wil je weg, verwijder dan je woning of je account.",
                StatusCodes.Status400BadRequest);
        }

        var doel = leden.FirstOrDefault(u => u.Id == userId);
        if (doel is null) return Results.NotFound();

        await NaarEigenWoningAsync(db, doel, clock.GetUtcNow(), ct);
        intrekking.Vergeten(doel.Id);
        return Results.NoContent();
    }

    internal static async Task<IResult> VerlatenAsync(
        HttpContext http, AppDbContext db, TimeProvider clock, TokenService tokens, SessieIntrekking intrekking,
        CancellationToken ct)
    {
        if (http.User.GetHouseholdId() is not { } woning) return Results.Forbid();
        var ik = http.User.GetUserId();

        var leden = await HuishoudLeden.LedenAsync(db, woning, ct);
        var ikZelf = leden.FirstOrDefault(u => u.Id == ik);
        if (ikZelf is null) return Results.Forbid();

        if (leden.Count == 1)
        {
            return Probleem("Je zit alleen in dit huishouden.", StatusCodes.Status409Conflict);
        }

        if (HuishoudLeden.Eigenaar(leden)?.Id == ik)
        {
            return Probleem("Als eigenaar kun je het huishouden niet verlaten. Haal eerst de anderen weg.",
                StatusCodes.Status409Conflict);
        }

        var nieuw = await NaarEigenWoningAsync(db, ikZelf, clock.GetUtcNow(), ct);
        intrekking.Vergeten(ikZelf.Id);
        var installer = await db.Installers.IgnoreQueryFilters().FirstAsync(i => i.Id == nieuw.InstallerId, ct);
        var (token, verloopt) = tokens.CreateToken(ikZelf);
        return Results.Ok(new AuthResponse(token, verloopt, HouseholdQueries.ToDto(nieuw),
            HouseholdQueries.ToDto(installer), ikZelf.Role));
    }

    /// <summary>
    /// Zet iemand in een nieuwe lege woning en trekt zijn tokens in. De oude woning blijft gewoon staan
    /// voor wie er nog in zit.
    /// </summary>
    private static async Task<Household> NaarEigenWoningAsync(
        AppDbContext db, User gebruiker, DateTimeOffset nu, CancellationToken ct)
    {
        var woning = HuishoudLeden.NieuweWoning(gebruiker, nu);
        db.Households.Add(woning);
        gebruiker.HouseholdId = woning.Id;
        gebruiker.HouseholdSince = nu;
        gebruiker.TokenGeneration++;
        await db.SaveChangesAsync(ct);
        return woning;
    }

    private static IResult Probleem(string titel, int status) => Results.Problem(title: titel, statusCode: status);
}
