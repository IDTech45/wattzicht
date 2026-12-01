using Wattzicht.Api.Data;
using Wattzicht.Shared;
using Wattzicht.Shared.Taal;

namespace Wattzicht.Api.Services;

/// <summary>
/// De twee berichten rond feedback: naar de beheerder dat er iets binnen is, en terug naar de
/// afzender als er iets mee gebeurd is.
///
/// Die tweede is de belangrijkste van de twee en wordt meestal vergeten. Feedback die in een put
/// valt krijg je één keer: wie nooit iets terughoort, schrijft het volgende niet meer op. Wie hoort
/// dat zijn punt is opgepakt, meldt het volgende wel. Daarom staat terugkoppelen hier als gewone
/// stap van het behandelen en niet als los knopje dat je kunt overslaan.
///
/// De beheerdersmail is Nederlands; die gaat naar onszelf. Het bericht aan de afzender gaat in de
/// taal waarin hij schreef.
/// </summary>
public interface IFeedbackMelding
{
    /// <summary>Meldt de beheerder dat er iets binnen is. Gooit nooit.</summary>
    Task MeldAsync(Feedback feedback, CancellationToken ct = default);

    /// <summary>Laat de afzender weten wat er met zijn punt gebeurd is. True als de mail eruit ging.</summary>
    Task<bool> KoppelTerugAsync(Feedback feedback, CancellationToken ct = default);
}

public sealed class FeedbackMelding(
    IMailVerzender mail,
    IConfiguration config,
    ILogger<FeedbackMelding> logger) : IFeedbackMelding
{
    /// <summary>Waar de melding heen gaat. Zie <see cref="AanmeldMelding"/>: één bericht per adres.</summary>
    private string[] Ontvangers =>
        (config["Mail:Beheerder"] ?? Environment.GetEnvironmentVariable("MAIL_BEHEERDER")
            ?? "ibo.dogan45@gmail.com")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public async Task MeldAsync(Feedback feedback, CancellationToken ct = default)
    {
        try
        {
            var onderwerp = $"Wattzicht {Soort(feedback.Soort).ToLowerInvariant()}: {EersteRegel(feedback.Tekst)}";
            var tekst = Beheerderstekst(feedback);

            foreach (var naar in Ontvangers)
            {
                var fout = await mail.VerstuurAsync(naar, onderwerp, tekst, ct);
                if (fout is not null) logger.LogWarning("Feedbackmelding naar {Naar} mislukt: {Fout}", naar, fout);
            }
        }
        catch (Exception ex)
        {
            // De opmerking staat al opgeslagen. Hier stuklopen zou die alsnog weggooien.
            logger.LogError(ex, "Feedbackmelding voor {Id} is niet verstuurd", feedback.Id);
        }
    }

    public async Task<bool> KoppelTerugAsync(Feedback feedback, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(feedback.Email)) return false;

        // Alleen bij een uitkomst. "Nieuw" is geen nieuws, en een mail zonder nieuws leert mensen af
        // om de volgende open te maken.
        //
        // De sleutels staan hier voluit en worden niet samengesteld uit de status. Dat leest niet
        // alleen beter, het is ook wat de taaltest kan vinden: die zoekt letterlijk naar elke
        // sleutel en een sleutel die hij niet ziet telt als dode tekst.
        (string Onderwerp, string Tekst)? sleutels = feedback.Status switch
        {
            FeedbackStatus.Opgepakt =>
                ("mail.feedback.opgepakt.onderwerp", "mail.feedback.opgepakt.tekst"),
            FeedbackStatus.Gedaan =>
                ("mail.feedback.gedaan.onderwerp", "mail.feedback.gedaan.tekst"),
            FeedbackStatus.NietGedaan =>
                ("mail.feedback.nietgedaan.onderwerp", "mail.feedback.nietgedaan.tekst"),
            _ => null,
        };
        if (sleutels is not { } sleutel) return false;

        try
        {
            var taal = feedback.Taal;
            var fout = await mail.VerstuurAsync(
                feedback.Email,
                Teksten.T(taal, sleutel.Onderwerp),
                string.Format(
                    Teksten.Cultuur(taal),
                    Teksten.T(taal, sleutel.Tekst),
                    feedback.Tekst),
                ct);

            if (fout is not null)
            {
                logger.LogWarning("Terugkoppeling op {Id} mislukt: {Fout}", feedback.Id, fout);
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Terugkoppeling op {Id} is niet verstuurd", feedback.Id);
            return false;
        }
    }

    /// <summary>
    /// Wat er in de beheerdersmail staat. Apart en zonder verzendwerk eromheen, zodat een test kan
    /// nakijken dat het scherm en de versie erin staan: zonder die twee is de helft van de feedback
    /// niet na te lopen.
    /// </summary>
    public static string Beheerderstekst(Feedback feedback)
    {
        var regels = new List<string>
        {
            Soort(feedback.Soort),
            string.Empty,
            feedback.Tekst,
            string.Empty,
            $"Scherm   : {feedback.Scherm ?? "niet meegegeven"}",
            $"Versie   : {feedback.AppVersie ?? "onbekend"} ({feedback.Platform ?? "onbekend"})",
            $"Taal     : {feedback.Taal}",
            $"Antwoord : {(string.IsNullOrWhiteSpace(feedback.Email) ? "wil hij niet" : feedback.Email)}",
        };

        return string.Join("\n", regels);
    }

    private static string Soort(FeedbackSoort soort) => soort switch
    {
        FeedbackSoort.Beter => "Dit kan beter",
        FeedbackSoort.Fout => "Dit klopt niet",
        FeedbackSoort.Idee => "Dit mis ik",
        FeedbackSoort.Goed => "Dit bevalt juist",
        _ => "Opmerking",
    };

    /// <summary>De eerste zin in het onderwerp, zodat een postvak vol meldingen leesbaar blijft.</summary>
    private static string EersteRegel(string tekst)
    {
        var eerste = tekst.Split('\n')[0].Trim();
        return eerste.Length <= 70 ? eerste : eerste[..67] + "…";
    }
}
