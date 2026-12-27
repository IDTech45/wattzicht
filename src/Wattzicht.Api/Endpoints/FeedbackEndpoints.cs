using Microsoft.EntityFrameworkCore;
using Wattzicht.Api.Data;
using Wattzicht.Api.Services;
using Wattzicht.Shared;

namespace Wattzicht.Api.Endpoints;

/// <summary>
/// Waar iemand kwijt kan wat er beter kan.
///
/// Wattzicht had hier niets voor. Een bewoner kon een storing melden en verder niets, en dat is een
/// ander soort bericht: een storing gaat over iets dat kapot is, en dit gaat over iets dat werkt
/// maar beter kan. Dat laatste hoor je alleen als je het vraagt en als het makkelijk is.
///
/// Twee dingen maken het verschil tussen een formulier dat gebruikt wordt en een formulier dat er
/// alleen staat. Het eerste is dat wij het scherm, de versie en het platform zelf meesturen, zodat
/// de afzender niets hoeft uit te leggen. Het tweede is de terugkoppeling: wie hoort dat zijn punt
/// is opgepakt schrijft het volgende ook op, en wie nooit iets hoort schrijft nooit meer iets.
/// Daarom zit de status hier en niet alleen in een notitieblok.
/// </summary>
public static class FeedbackEndpoints
{
    /// <summary>Langer dan dit leest niemand, en het past ook niet in de kolom.</summary>
    private const int MaxTekst = 4000;

    /// <summary>Zoveel opmerkingen mag één account per dag insturen.</summary>
    internal const int MaxPerDag = 5;

    /// <summary>Korter dan dit is geen opmerking maar een misklik.</summary>
    private const int MinTekst = 3;

    public static IEndpointRouteBuilder MapFeedbackEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/feedback", VerstuurAsync)
            .RequireAuthorization()
            .WithTags("Feedback")
            .WithSummary("Slaat op wat iemand beter vindt kunnen en meldt het aan de beheerder.")
            .Produces(StatusCodes.Status201Created)
            .ProducesValidationProblem();

        var beheer = app.MapGroup("/admin/feedback")
            .RequireAuthorization(AuthPolicies.Admin)
            .WithTags("Beheer");

        beheer.MapGet("/", LijstAsync)
            .WithSummary("Alles wat er binnenkwam, nieuwste eerst.")
            .Produces<IReadOnlyList<FeedbackDto>>();

        beheer.MapPost("/{id:guid}", BehandelAsync)
            .WithSummary("Zet de status en de notitie, en koppelt desgewenst terug naar de afzender.")
            .Produces<FeedbackDto>()
            .Produces(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> VerstuurAsync(
        FeedbackRequest request,
        HttpContext http,
        AppDbContext db,
        IFeedbackMelding melding,
        TimeProvider clock,
        CancellationToken ct)
    {
        var tekst = request.Tekst?.Trim() ?? string.Empty;
        if (tekst.Length is < MinTekst or > MaxTekst)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["tekst"] = [$"Schrijf iets van {MinTekst} tot {MaxTekst} tekens."],
            });
        }

        if (!Enum.IsDefined(request.Soort))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["soort"] = ["Onbekende soort."],
            });
        }

        var huishouden = http.User.GetHouseholdId();
        var gebruiker = http.User.GetUserId();

        // Het adres uit het token en niet uit het verzoek: anders kan iemand een antwoord naar een
        // willekeurig adres laten sturen.
        var email = gebruiker == Guid.Empty
            ? null
            : await db.Users.IgnoreQueryFilters()
                .Where(u => u.Id == gebruiker)
                .Select(u => u.Email)
                .FirstOrDefaultAsync(ct);

        // Vijf opmerkingen per dag per account. Elke opmerking is een mail naar de beheerder; zonder grens
        // kan één (onbevestigd) account die postbus laten vollopen.
        var sinds = clock.GetUtcNow().AddDays(-1);
        if (gebruiker != Guid.Empty
            && await db.Feedback.CountAsync(f => f.UserId == gebruiker && f.CreatedAt >= sinds, ct) >= MaxPerDag)
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        var feedback = new Feedback
        {
            Id = Guid.NewGuid(),
            HouseholdId = huishouden,
            UserId = gebruiker == Guid.Empty ? null : gebruiker,
            Email = request.WilAntwoord ? email : null,
            Soort = request.Soort,
            Tekst = tekst,
            Scherm = Kort(request.Scherm, 60),
            AppVersie = Kort(request.AppVersie, 40),
            Platform = Kort(request.Platform, 20),
            Taal = http.Request.Taal(),
            Status = FeedbackStatus.Nieuw,
            CreatedAt = clock.GetUtcNow(),
        };

        db.Feedback.Add(feedback);
        await db.SaveChangesAsync(ct);

        // Melden mag het opslaan nooit omver trekken; de opmerking staat er al.
        await melding.MeldAsync(feedback, ct);

        return Results.Created($"/feedback/{feedback.Id}", new { id = feedback.Id });
    }

    private static async Task<IResult> LijstAsync(AppDbContext db, CancellationToken ct)
    {
        var rijen = await db.Feedback
            .OrderByDescending(f => f.CreatedAt)
            .Select(f => new FeedbackDto(
                f.Id,
                f.Soort.ToString(),
                f.Tekst,
                f.Scherm,
                f.AppVersie,
                f.Platform,
                f.Taal,
                f.Status.ToString(),
                f.Notitie,
                f.Email,
                f.Household != null ? f.Household.Name : null,
                f.CreatedAt,
                f.BehandeldAt,
                f.TeruggekoppeldAt))
            .ToListAsync(ct);

        return Results.Ok(rijen);
    }

    private static async Task<IResult> BehandelAsync(
        Guid id,
        FeedbackBehandelRequest request,
        AppDbContext db,
        IFeedbackMelding melding,
        TimeProvider clock,
        CancellationToken ct)
    {
        if (!Enum.TryParse<FeedbackStatus>(request.Status, ignoreCase: true, out var status))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["status"] = ["Onbekende status."],
            });
        }

        var feedback = await db.Feedback.FirstOrDefaultAsync(f => f.Id == id, ct);
        if (feedback is null) return Results.NotFound();

        var veranderd = feedback.Status != status;
        feedback.Status = status;
        feedback.Notitie = Kort(request.Notitie, 4000);
        if (veranderd) feedback.BehandeldAt = clock.GetUtcNow();

        // Terugkoppelen is wat mensen een tweede keer laat schrijven, dus het staat hier en niet in
        // een los knopje dat je vergeet. Alleen als de afzender een antwoord wilde, en alleen als er
        // echt iets veranderd is: een mail met hetzelfde nieuws is geen bericht maar ruis.
        if (request.KoppelTerug && veranderd && !string.IsNullOrWhiteSpace(feedback.Email))
        {
            if (await melding.KoppelTerugAsync(feedback, ct))
            {
                feedback.TeruggekoppeldAt = clock.GetUtcNow();
            }
        }

        await db.SaveChangesAsync(ct);

        return Results.Ok(new FeedbackDto(
            feedback.Id, feedback.Soort.ToString(), feedback.Tekst, feedback.Scherm, feedback.AppVersie,
            feedback.Platform, feedback.Taal, feedback.Status.ToString(), feedback.Notitie, feedback.Email,
            null, feedback.CreatedAt, feedback.BehandeldAt, feedback.TeruggekoppeldAt));
    }

    private static string? Kort(string? waarde, int max)
    {
        if (string.IsNullOrWhiteSpace(waarde)) return null;
        var schoon = waarde.Trim();
        return schoon.Length <= max ? schoon : schoon[..max];
    }
}
