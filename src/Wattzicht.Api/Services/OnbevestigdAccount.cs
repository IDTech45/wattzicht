using Wattzicht.Api.Data;

namespace Wattzicht.Api.Services;

/// <summary>
/// Wat er gebeurt als iemand met Google of Apple binnenkomt op een adres dat al een account heeft dat
/// nooit is bevestigd.
///
/// Aanmelden vraagt geen bewijs dat het adres van jou is. Wie zich met het adres van een ander
/// aanmeldde, kon dus een account klaarzetten met een eigen wachtwoord. Kwam de echte eigenaar later
/// met "doorgaan met Google", dan werd hij op dat account gezet en bleef het wachtwoord van de ander
/// werken: die kon meelezen en zijn token zeven dagen lang vernieuwen.
///
/// De provider bewijst nu dat dit adres van de persoon voor ons is. Dat bewijs wint: het eerder
/// gekozen wachtwoord verdwijnt (wie het wil kan een nieuw wachtwoord instellen via "wachtwoord
/// vergeten"), alle lopende sessies worden ingetrokken en openstaande sleutels uit mails vervallen.
/// </summary>
public static class OnbevestigdAccount
{
    /// <summary>Eist het account op voor de persoon die zojuist het adres bewees. Geeft false als er niets te doen was.</summary>
    public static bool Opeisen(User gebruiker, DateTimeOffset nu)
    {
        if (gebruiker.EmailVerifiedAt is not null) return false;

        gebruiker.PasswordHash = string.Empty;
        gebruiker.TokenGeneration++;
        gebruiker.VerifyTokenHash = null;
        gebruiker.VerifyTokenExpiresAt = null;
        gebruiker.ResetTokenHash = null;
        gebruiker.ResetTokenExpiresAt = null;
        gebruiker.EmailVerifiedAt = nu;
        return true;
    }
}
