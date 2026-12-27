using System.Net;
using Wattzicht.Api.Connectors;

namespace Wattzicht.Api.Tests;

/// <summary>
/// Bij Alfen, Peblar en Sessy typt de bewoner het adres in dat onze server daarna belt. Wat een bewoner
/// daar invult mag nooit leiden naar ons eigen netwerk: de database, de andere containers op het
/// Docker-netwerk, het Dokploy-paneel of de metadata van de hoster.
/// </summary>
public sealed class ServerAdresTests
{
    [Theory]
    [InlineData("alfen.mijnhuis.nl")]
    [InlineData("alfen.mijnhuis.nl:8443")]
    [InlineData("93.184.216.34")]
    [InlineData("93.184.216.34:443")]
    [InlineData("2606:2800:220:1:248:1893:25c8:1946")]
    [InlineData("[2606:2800:220:1:248:1893:25c8:1946]:8443")]
    public void Een_openbaar_adres_mag(string adres)
    {
        Assert.True(ServerAdres.Controleer(adres, out var reden), reden);
    }

    [Theory]
    [InlineData("wattzicht-postgres:5432")]    // naam van een container op het Docker-netwerk
    [InlineData("laadcash-api")]
    [InlineData("dokploy:3000")]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("172.17.0.1")]                  // de Docker-brug
    [InlineData("172.18.0.5:8080")]
    [InlineData("10.0.1.4")]                    // overlay-netwerk
    [InlineData("192.168.1.50")]                // thuisnetwerk: onze server kan er toch niet bij
    [InlineData("169.254.169.254")]             // metadata van de hoster
    [InlineData("100.64.0.9")]                  // CGNAT
    [InlineData("0.0.0.0")]
    [InlineData("::1")]
    [InlineData("fd00::1")]
    [InlineData("fe80::1")]
    [InlineData("::ffff:10.0.0.1")]             // IPv4 in een IPv6-jasje
    [InlineData("sessy-1234.local")]
    [InlineData("nas.lan")]
    [InlineData("db.internal")]
    [InlineData("postgres.docker")]
    public void Een_intern_adres_mag_niet(string adres)
    {
        Assert.False(ServerAdres.Controleer(adres, out var reden));
        Assert.False(string.IsNullOrWhiteSpace(reden));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https://alfen.mijnhuis.nl")]
    [InlineData("alfen.mijnhuis.nl/api")]
    [InlineData("alfen.mijnhuis.nl?x=1")]
    [InlineData("user@alfen.mijnhuis.nl")]
    [InlineData("alfen.mijnhuis.nl#x")]
    [InlineData("alfen mijnhuis.nl")]
    [InlineData("alfen.mijnhuis.nl:0")]
    [InlineData("alfen.mijnhuis.nl:99999")]
    [InlineData("alfen.mijnhuis.nl:abc")]
    [InlineData("alfen..mijnhuis.nl")]
    [InlineData("-alfen.mijnhuis.nl")]
    public void Wat_geen_kaal_adres_is_wordt_geweigerd(string adres)
    {
        Assert.False(ServerAdres.Controleer(adres, out _));
    }

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("1.1.1.1", true)]
    [InlineData("172.15.255.255", true)]       // net buiten 172.16.0.0/12
    [InlineData("172.32.0.1", true)]
    [InlineData("100.63.255.255", true)]
    [InlineData("100.128.0.1", true)]
    [InlineData("172.16.0.1", false)]
    [InlineData("172.31.255.255", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    public void Alleen_openbare_ip_adressen_tellen(string ip, bool verwacht)
    {
        Assert.Equal(verwacht, ServerAdres.IsPubliekIp(IPAddress.Parse(ip)));
    }
}
