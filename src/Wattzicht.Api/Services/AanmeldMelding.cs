using Wattzicht.Api.Data;

namespace Wattzicht.Api.Services;

/// <summary>
/// Meldt het aan de beheerder zodra er iemand een account maakt.
///
/// Bij LaadCash bestond dit al en bij Wattzicht niet: aanmeldingen kwamen binnen zonder dat iemand
/// het merkte. Dat is precies hoe je mist dat er 139 van de 145 woningen door een bot waren
/// aangemaakt; dat viel pas op toen iemand de database bekeek.
///
/// Platte tekst en per adres één bericht, want de mailverzender neemt één ontvanger tegelijk.
/// Mislukt het versturen, dan mag de aanmelding daar nooit op stuklopen: het account staat er al en
/// dit is een bericht erover.
/// </summary>
public interface IAanmeldMelding
{
    Task MeldAsync(User gebruiker, Household woning, Installer? installateur, string herkomst,
        CancellationToken ct = default);
}

public sealed class AanmeldMelding(
    IMailVerzender mail,
    IConfiguration config,
    ILogger<AanmeldMelding> logger) : IAanmeldMelding
{
    /// <summary>
    /// Waar de melding heen gaat. In te stellen met MAIL_BEHEERDER (of Mail:Beheerder), met komma's
    /// voor meerdere adressen. Zonder instelling gaat hij naar het adres van de eigenaar, want een
    /// melding die nergens heen gaat is geen melding.
    /// </summary>
    private string[] Ontvangers =>
        (config["Mail:Beheerder"] ?? Environment.GetEnvironmentVariable("MAIL_BEHEERDER")
            ?? "ibo.dogan45@gmail.com")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public async Task MeldAsync(User gebruiker, Household woning, Installer? installateur,
        string herkomst, CancellationToken ct = default)
    {
        try
        {
            var regels = new List<string>
            {
                "Er heeft zich iemand aangemeld bij Wattzicht.",
                "",
                $"E-mail      : {gebruiker.Email}",
                $"Woning      : {woning.Name}",
                $"Plaats      : {woning.City ?? "niet opgegeven"}",
                $"Abonnement  : {woning.Plan}",
                $"Aangemeld via: {herkomst}",
            };

            // Alleen noemen als er echt een installateur achter zit. De systeeminstallateur is onze
            // eigen standaardwaarde en zegt niets.
            if (installateur is not null && installateur.Id != SysteemInstallateur.Id)
            {
                regels.Add($"Installateur: {installateur.Name}");
            }

            regels.Add("");
            regels.Add("Let op: het e-mailadres is nog niet bevestigd. Pas als diegene op de link in");
            regels.Add("zijn mail klikt, blijft het account staan. Een onbevestigd account zonder");
            regels.Add("apparaten wordt na zeven dagen opgeruimd.");

            var tekst = string.Join("\n", regels);
            var onderwerp = $"Nieuwe aanmelding Wattzicht: {gebruiker.Email}";

            foreach (var naar in Ontvangers)
            {
                var fout = await mail.VerstuurAsync(naar, onderwerp, tekst, ct);
                if (fout is not null) logger.LogWarning("Aanmeldmelding naar {Naar} mislukt: {Fout}", naar, fout);
            }
        }
        catch (Exception ex)
        {
            // Melden mag de aanmelding nooit omver trekken.
            logger.LogError(ex, "Aanmeldmelding voor {Email} is niet verstuurd", gebruiker.Email);
        }
    }
}
