using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Wattzicht.Api.Data;
using Wattzicht.Shared.Taal;

namespace Wattzicht.Api.Services;

/// <summary>
/// Wachtwoord vergeten: sleutel maken, mail sturen, nieuw wachtwoord zetten.
///
/// Waarom dit bestaat: tot vandaag kon een bewoner die zijn wachtwoord kwijt was er niet meer in.
/// Er was wél een scherm om je wachtwoord te wijzigen, maar daarvoor moet je ingelogd zijn, en dat
/// is precies wat niet lukt. Wie met Google of Apple binnenkwam heeft geen wachtwoord en hoeft dit
/// niet; iedereen die zich met een e-mailadres aanmeldde had geen weg terug.
///
/// De opzet is dezelfde als bij <see cref="Emailbevestiging"/>, en met opzet: de sleutel staat
/// alleen in de mail, in de database ligt zijn SHA-256, en de link wordt nagekeken door de
/// meegestuurde sleutel te hashen en te vergelijken. Een gestolen database is daarmee geen stapel
/// werkende herstellinks.
///
/// Twee dingen zijn hier strenger dan bij de bevestiging, omdat deze sleutel een account opent:
///
/// 1. Hij gaat twee uur mee in plaats van zeven dagen. Een herstelmail lees je meteen; een link die
///    een week in een postvak blijft liggen is alleen maar langer een sleutel onder de mat.
/// 2. Hij is eenmalig. Zodra het wachtwoord is gezet gaat de sleutel weg, ook als iemand de mail
///    doorstuurt of de link bewaart.
///
/// En één ding is met opzet onbehulpzaam: de aanvraag zegt nooit of een adres bij ons bekend is.
/// Anders is dit formulier een manier om uit te zoeken wie er klant is.
/// </summary>
public sealed class Wachtwoordherstel(
    AppDbContext db,
    IMailVerzender mail,
    PasswordHasher hasher,
    TimeProvider clock,
    ILogger<Wachtwoordherstel> logger)
{
    /// <summary>Hoe lang een herstelsleutel werkt.</summary>
    public static readonly TimeSpan Geldigheid = TimeSpan.FromHours(2);

    /// <summary>
    /// Hoe lang er tussen twee herstelmails moet zitten.
    ///
    /// Zonder die pauze kan een vreemde het postvak van iemand anders laten vollopen met mails van
    /// ons: het adres is van hem, de knop is van ons.
    /// </summary>
    public static readonly TimeSpan PauzeTussenMails = TimeSpan.FromMinutes(2);

    /// <summary>Het kortste wachtwoord dat we accepteren. Gelijk aan de eis bij het aanmelden.</summary>
    public const int MinimumLengte = 8;

    /// <summary>De SHA-256 van een sleutel, in kleine letters hex.</summary>
    public static string Hash(string sleutel) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sleutel))).ToLowerInvariant();

    /// <summary>
    /// Vraagt een herstelmail aan voor dit adres.
    ///
    /// Geeft altijd niets terug, en dat is het punt: de aanroeper mag niet kunnen zien of het adres
    /// bestaat. Onbekend adres, een account dat met Google of Apple is aangemaakt, of een mail die
    /// twee minuten geleden al is verstuurd leveren alle drie hetzelfde antwoord op.
    /// </summary>
    public async Task VraagAanAsync(string? email, string basisUrl, string taal, CancellationToken ct = default)
    {
        var adres = (email ?? "").Trim().ToLowerInvariant();
        if (adres.Length == 0) return;

        var gebruiker = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Email == adres, ct);
        if (gebruiker is null)
        {
            // Bewust geen waarschuwing in het log met het adres erin: dat maakt van onze logs
            // alsnog een lijst van adressen die iemand heeft geprobeerd.
            logger.LogInformation("Herstelmail gevraagd voor een adres dat niet bestaat.");
            return;
        }

        var nu = clock.GetUtcNow();
        if (gebruiker.ResetMailSentAt is not null && nu - gebruiker.ResetMailSentAt.Value < PauzeTussenMails)
        {
            logger.LogInformation("Herstelmail voor {Gebruiker} overgeslagen; de pauze loopt nog.", gebruiker.Id);
            return;
        }

        // Wie met Google of Apple binnenkwam heeft geen wachtwoord om te herstellen. Een herstellink zou hem
        // naar een scherm leiden waar hij een wachtwoord zet dat hij nooit gebruikt. Hij krijgt wel een mail
        // die zegt hoe hij wél binnenkomt: stil blijven liet Murat Goncu (29-12-2026) wachten op iets dat
        // nooit kwam. De mail gaat alleen naar de eigenaar van het adres, dus dit verklapt niets aan een vreemde.
        if (string.IsNullOrEmpty(gebruiker.PasswordHash))
        {
            gebruiker.ResetMailSentAt = nu;
            await db.SaveChangesAsync(ct);

            var uitleg = await mail.VerstuurAsync(
                gebruiker.Email,
                Teksten.T(taal, "mail.herstel.provider.onderwerp"),
                Teksten.T(taal, "mail.herstel.provider.tekst"),
                ct);
            if (uitleg is not null)
                logger.LogWarning("Uitleg inloggen met provider aan {Gebruiker} niet verstuurd: {Fout}", gebruiker.Id, uitleg);
            return;
        }

        // 32 bytes willekeur, url-veilig. Dit is de enige drempel tussen een vreemde en dit account.
        var sleutel = Base64Url(RandomNumberGenerator.GetBytes(32));

        gebruiker.ResetTokenHash = Hash(sleutel);
        gebruiker.ResetTokenExpiresAt = nu + Geldigheid;
        gebruiker.ResetMailSentAt = nu;
        await db.SaveChangesAsync(ct);

        var link = $"{basisUrl.TrimEnd('/')}/wachtwoord-herstellen?token={sleutel}";
        var uren = (int)Geldigheid.TotalHours;
        var fout = await mail.VerstuurAsync(
            gebruiker.Email,
            Teksten.T(taal, "mail.herstel.onderwerp"),
            string.Format(Teksten.Cultuur(taal), Teksten.T(taal, "mail.herstel.tekst"), link, uren),
            ct);

        if (fout is not null)
            logger.LogWarning("Herstelmail aan {Gebruiker} niet verstuurd: {Fout}", gebruiker.Id, fout);
    }

    /// <summary>Waarom een herstelpoging niet lukte, of dat hij lukte.</summary>
    public enum Uitkomst
    {
        Gelukt,

        /// <summary>De sleutel bestaat niet, is al gebruikt of is verlopen.</summary>
        SleutelDeugtNiet,

        /// <summary>Het nieuwe wachtwoord is te kort.</summary>
        WachtwoordTeKort,
    }

    /// <summary>
    /// Zet een nieuw wachtwoord met de sleutel uit de mail.
    ///
    /// Of de sleutel deugt en of hij verlopen is geven hetzelfde antwoord. Het verschil zou een
    /// buitenstaander vertellen dat hij de goede sleutel te pakken had maar te laat was, en dat is
    /// precies het soort hint dat je niet geeft.
    ///
    /// Het adres is hierna ook bevestigd. Wie een mail van ons kon openen heeft bewezen dat het
    /// postvak van hem is, en dat is precies wat de bevestiging vraagt.
    /// </summary>
    public async Task<(Uitkomst Uitkomst, User? Gebruiker)> HerstelAsync(
        string? sleutel, string? nieuwWachtwoord, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sleutel)) return (Uitkomst.SleutelDeugtNiet, null);
        if ((nieuwWachtwoord ?? "").Length < MinimumLengte) return (Uitkomst.WachtwoordTeKort, null);

        var hash = Hash(sleutel);
        var gebruiker = await db.Users.IgnoreQueryFilters()
            .Include(u => u.Household)
            .Include(u => u.Installer)
            .FirstOrDefaultAsync(u => u.ResetTokenHash == hash, ct);
        if (gebruiker is null) return (Uitkomst.SleutelDeugtNiet, null);

        var nu = clock.GetUtcNow();
        if (gebruiker.ResetTokenExpiresAt is null || gebruiker.ResetTokenExpiresAt < nu)
            return (Uitkomst.SleutelDeugtNiet, null);

        gebruiker.PasswordHash = hasher.Hash(nieuwWachtwoord!);

        // Eenmalig: de sleutel is op zodra hij is gebruikt.
        gebruiker.ResetTokenHash = null;
        gebruiker.ResetTokenExpiresAt = null;

        gebruiker.EmailVerifiedAt ??= nu;

        // Wie zijn wachtwoord kwijt is, is soms ook een token kwijt: alle bestaande sessies gaan eruit.
        // De bewoner krijgt hieronder meteen een nieuw token.
        gebruiker.TokenGeneration++;

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Wachtwoord van {Gebruiker} opnieuw ingesteld via een herstellink.", gebruiker.Id);
        return (Uitkomst.Gelukt, gebruiker);
    }

    /// <summary>Base64 zonder opvulling en zonder tekens die in een url iets anders betekenen.</summary>
    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
