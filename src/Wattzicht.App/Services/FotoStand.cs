#if DEBUG
namespace Wattzicht.App.Services;

/// <summary>
/// Alleen voor de winkelbeelden: de workflow screenshots-ios.yml geeft het beoordelingsaccount en een
/// scherm mee, en de app opent zich daar.
///
/// Op 31-12-2026 kwam geen enkele tik in de simulator aan en leverde de workflow twee keer het
/// inlogscherm op. Dit bestand zit niet in een releasebuild.
/// </summary>
public static class FotoStand
{
    /// <summary>Het scherm om te openen, of null als de app gewoon gestart is.</summary>
    public static string? Scherm => Lees("WATTZICHT_FOTO_SCHERM");

    public static async Task InloggenAsync(AuthService auth, ApiClient api)
    {
        if (Scherm is null || await auth.IsLoggedInAsync()) return;
        if (Lees("WATTZICHT_FOTO_EMAIL") is not { } email || Lees("WATTZICHT_FOTO_WACHTWOORD") is not { } wachtwoord) return;

        await auth.LoginAsync(email, wachtwoord);

        // Het beoordelingsaccount heet "Proefwoning App Review" en had geen plaats, en zo stond het ook in de winkel.
        if (auth.Household is { } woning && woning.Name.StartsWith("Proefwoning", StringComparison.OrdinalIgnoreCase))
            auth.ZetHuishouden(await api.WoningBijwerkenAsync(new(Name: "Thuis", City: "Enschede", PvPeakKw: 4.2, Bewoners: 3)));
    }

    private static string? Lees(string naam) =>
        Environment.GetEnvironmentVariable(naam) is { Length: > 0 } waarde ? waarde : null;
}
#endif
