using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Wattzicht.App.Services;

namespace Wattzicht.App.Platforms.iOS;

/// <summary>
/// Inloggen met Apple of Google op de iPhone.
///
/// Apple loopt via de bestaande <see cref="AppleLoginIos"/>; die blijft precies zoals hij was. Google
/// is hier nieuw bij gekomen, zodat de iPhone-app dezelfde twee knoppen heeft als de Android-app.
///
/// Waarom Google op iOS anders gaat dan op Android: op Android doet Google Play de aanmelding. Op de
/// iPhone is er geen tegenhanger die wij zonder een zwaar, broos pakket kunnen aanspreken. Daarom de
/// standaardweg van .NET MAUI: <see cref="WebAuthenticator"/> opent Google's eigen aanmeldscherm in
/// een veilig venster en vangt het antwoord op via het omgekeerde client-id als terugkeeradres (dat
/// adres staat als URL-scheme in de Info.plist).
///
/// Het is bewust de autorisatiecode-flow met PKCE, niet de kortere implicit-flow: Google wil dat zo
/// voor een app-client zonder geheim, en alleen deze flow geeft een id-token dat onze server
/// vertrouwt. De code wisselen we daarna zelf in bij Google voor dat token. De ontvanger van het
/// token is het iOS-client-id, en dat staat bij ExternalAuth:GoogleClientIds al in de serverlijst.
/// </summary>
public sealed class SocialeLoginIos : ISocialeLogin
{
    // Het iOS-client-id van het Cloud-project wattzicht (aangemaakt 05-12-2026, bundel nl.wattzicht.app).
    private const string IOSClientId =
        "664049832837-ibh2ikl6o8il1vfb5sfr9hhgu7ojppvr.apps.googleusercontent.com";

    // Het terugkeeradres: het omgekeerde client-id. Hetzelfde staat als URL-scheme in de Info.plist,
    // anders komt Google na het kiezen van een account nergens terug.
    private const string Terugkeerschema =
        "com.googleusercontent.apps.664049832837-ibh2ikl6o8il1vfb5sfr9hhgu7ojppvr";

    private const string RedirectUri = Terugkeerschema + ":/oauth2redirect";
    private const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    // Apple blijft via de bestaande uitvoering lopen; die raken we niet aan.
    private readonly AppleLoginIos _apple = new();

    public bool Ondersteunt(string provider) =>
        _apple.Ondersteunt(provider)
        || string.Equals(provider, "google", StringComparison.OrdinalIgnoreCase);

    public async Task<SocialeLoginUitkomst> TokenAsync(string provider, CancellationToken ct = default)
    {
        if (string.Equals(provider, "apple", StringComparison.OrdinalIgnoreCase))
        {
            return await _apple.TokenAsync(provider, ct);
        }

        if (!string.Equals(provider, "google", StringComparison.OrdinalIgnoreCase))
        {
            return SocialeLoginUitkomst.Mislukt(Taal.T("sociaal.manier-onbekend"));
        }

        try
        {
            // PKCE: een geheim dat alleen deze app kent, waarvan we Google vooraf alleen de
            // versleutelde vorm geven. Zo kan niemand die de teruggegeven code onderschept die
            // inwisselen; dat kan alleen wie het oorspronkelijke geheim heeft.
            var verifier = MaakVerifier();
            var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

            var authUrl = new Uri(
                AuthEndpoint +
                "?client_id=" + Uri.EscapeDataString(IOSClientId) +
                "&redirect_uri=" + Uri.EscapeDataString(RedirectUri) +
                "&response_type=code" +
                "&scope=" + Uri.EscapeDataString("openid email profile") +
                "&code_challenge=" + challenge +
                "&code_challenge_method=S256");
            var callbackUrl = new Uri(RedirectUri);

            var antwoord = await WebAuthenticator.Default.AuthenticateAsync(authUrl, callbackUrl);

            if (!antwoord.Properties.TryGetValue("code", out var code) || string.IsNullOrEmpty(code))
            {
                return SocialeLoginUitkomst.Mislukt(Taal.T("sociaal.geen-token"));
            }

            var idToken = await WisselCodeInAsync(code, verifier, ct);
            return string.IsNullOrEmpty(idToken)
                ? SocialeLoginUitkomst.Mislukt(Taal.T("sociaal.geen-token"))
                : SocialeLoginUitkomst.Gelukt(idToken);
        }
        catch (TaskCanceledException)
        {
            // Zelf het venster wegvegen is geen fout.
            return SocialeLoginUitkomst.Weggeklikt();
        }
        catch (Exception e)
        {
            return SocialeLoginUitkomst.Mislukt(e.Message);
        }
    }

    // De code bij Google inwisselen voor het id-token. Een iOS-client heeft geen geheim, dus alleen
    // de code en de PKCE-verifier gaan mee; dat is precies waarvoor PKCE bedoeld is.
    private static async Task<string?> WisselCodeInAsync(string code, string verifier, CancellationToken ct)
    {
        using var response = await Http.PostAsync(TokenEndpoint, new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["client_id"] = IOSClientId,
                ["code"] = code,
                ["code_verifier"] = verifier,
                ["grant_type"] = "authorization_code",
                ["redirect_uri"] = RedirectUri,
            }), ct);

        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var inhoud = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
        return inhoud.TryGetProperty("id_token", out var t) ? t.GetString() : null;
    }

    private static string MaakVerifier()
    {
        var bytes = RandomNumberGenerator.GetBytes(64);
        return Base64Url(bytes);
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
