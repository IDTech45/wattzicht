using Xunit;

namespace Wattzicht.Api.Tests;

/// <summary>
/// Instellingen die de beveiliging dragen en nergens anders worden uitgeprobeerd dan in productie:
/// de proxy-kopregels, de beveiligingskoppen van de website, de netwerken in de compose en de back-up.
/// Deze test leest de bronbestanden, zoals AanmeldLimietTests.
/// </summary>
[Trait("LeestBronbestanden", "ja")]
public sealed class BeveiligingsInstellingenTests
{
    private static string Lees(params string[] pad)
    {
        var hier = new DirectoryInfo(AppContext.BaseDirectory);
        while (hier is not null && !File.Exists(Path.Combine(hier.FullName, "Wattzicht.sln")))
            hier = hier.Parent;
        Assert.NotNull(hier);
        return File.ReadAllText(Path.Combine(new[] { hier!.FullName }.Concat(pad).ToArray()));
    }

    [Fact]
    public void Nginx_geeft_het_adres_van_de_bezoeker_van_traefik_ongewijzigd_door()
    {
        var nginx = Lees("frontend", "nginx.conf");

        // Met $proxy_add_x_forwarded_for erbij ziet de API als laatste adres dat van Traefik, en delen alle
        // bezoekers van de website één teller voor aanmelden en wachtwoord herstellen.
        Assert.DoesNotContain("proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for", nginx, StringComparison.Ordinal);
        Assert.Contains("proxy_set_header X-Forwarded-For $wz_xff", nginx, StringComparison.Ordinal);
        Assert.Contains("proxy_set_header X-Forwarded-Proto $wz_proto", nginx, StringComparison.Ordinal);
        Assert.Contains("$http_x_forwarded_for", nginx, StringComparison.Ordinal);
    }

    [Fact]
    public void De_website_zet_beveiligingskoppen_op_de_pagina_zelf()
    {
        var nginx = Lees("frontend", "nginx.conf");
        var pagina = nginx[nginx.IndexOf("location / {", StringComparison.Ordinal)..];

        foreach (var kop in new[]
                 {
                     "X-Content-Type-Options", "X-Frame-Options", "Referrer-Policy",
                     "Content-Security-Policy", "Strict-Transport-Security", "Permissions-Policy",
                 })
        {
            Assert.Contains(kop, pagina, StringComparison.Ordinal);
        }

        Assert.Contains("frame-ancestors 'none'", pagina, StringComparison.Ordinal);
    }

    [Fact]
    public void De_database_hangt_niet_aan_het_gedeelde_netwerk()
    {
        var compose = Lees("docker-compose.yml");
        var postgres = compose[compose.IndexOf("  postgres:", StringComparison.Ordinal)..compose.IndexOf("  api:", StringComparison.Ordinal)];

        var zonderCommentaar = string.Join(Environment.NewLine,
            postgres.Split('\n').Where(r => !r.TrimStart().StartsWith('#')));
        Assert.Contains("wz-intern", zonderCommentaar, StringComparison.Ordinal);
        Assert.DoesNotContain("dokploy-network", zonderCommentaar, StringComparison.Ordinal);

        // En de api wijst met de unieke containernaam, niet met "postgres": die servicenaam bestaat ook bij
        // andere projecten op het gedeelde netwerk.
        Assert.Contains("Host=wattzicht-postgres;", compose, StringComparison.Ordinal);
    }

    [Fact]
    public void Een_back_up_zonder_wachtwoordzin_wordt_niet_geupload()
    {
        var script = Lees("scripts", "backup", "backup.sh");

        var upload = script.IndexOf("rclone copyto", StringComparison.Ordinal);
        var controle = script.IndexOf("BACKUP_PASSPHRASE ontbreekt", StringComparison.Ordinal);

        Assert.True(controle > 0, "De controle op de wachtwoordzin ontbreekt.");
        Assert.True(controle < upload, "De controle moet vóór de upload staan.");
    }

    [Fact]
    public void Wachtwoord_wijzigen_geeft_een_nieuw_token_en_trekt_de_andere_sessies_in()
    {
        var auth = Lees("src", "Wattzicht.Api", "Endpoints", "AuthEndpoints.cs");
        var wijzigen = auth[auth.IndexOf("private static async Task<IResult> WachtwoordWijzigenAsync(", StringComparison.Ordinal)..];
        wijzigen = wijzigen[..wijzigen.IndexOf("RefreshAsync(", StringComparison.Ordinal)];

        Assert.Contains("TokenGeneration++", wijzigen, StringComparison.Ordinal);
        Assert.Contains("BuildResponse(gebruiker, tokens)", wijzigen, StringComparison.Ordinal);
    }

    [Fact]
    public void Herstellen_en_opnieuw_versturen_hebben_een_eigen_limiet_los_van_aanmelden()
    {
        var auth = Lees("src", "Wattzicht.Api", "Endpoints", "AuthEndpoints.cs");

        foreach (var route in new[] { "\"/password/forgot\"", "\"/password/reset\"", "\"/verify/resend\"" })
        {
            var vanaf = auth[auth.IndexOf(route, StringComparison.Ordinal)..];
            var tot = vanaf.IndexOf(";", StringComparison.Ordinal);
            Assert.Contains("RequireRateLimiting(HerstelLimiet)", vanaf[..(tot + 400)], StringComparison.Ordinal);
        }

        Assert.Contains("RequireRateLimiting(InlogLimiet)", auth[auth.IndexOf("\"/external\"", StringComparison.Ordinal)..][..600],
            StringComparison.Ordinal);
    }
}
