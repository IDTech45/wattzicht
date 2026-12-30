using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Wattzicht.Api.Connectors;
using Wattzicht.Shared;

namespace Wattzicht.Api.Tests.Connectors;

/// <summary>
/// Een Alfen, Peblar of Sessy hangt thuis op een adres als 192.168.1.42. Onze server kan daar nooit bij, dus
/// een proefaanroep vanaf hier faalt altijd en weigerde de koppeling onterecht: wie zijn paal thuis wilde
/// koppelen kreeg "geen Alfen te bereiken", ook met alles goed ingevuld. Het uitlezen doet de app; de server
/// legt de koppeling alleen vast, zoals bij Enphase al zo was.
///
/// Wat er niet mag veranderen: de server belt nooit een adres binnen het huis, en een adres buiten het huis
/// gaat nog steeds door de controle op openbare adressen.
/// </summary>
public sealed class ThuisAdresKoppelenTests
{
    /// <summary>Een client die niets mag bellen. Elke aanroep laat de test falen.</summary>
    private sealed class MagNietBellen : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(new Verbieden());

        private sealed class Verbieden : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
                throw new InvalidOperationException($"De server mag {request.RequestUri} niet bellen.");
        }
    }

    private static ConnectRequest Aanvraag(DeviceBrand merk, params (string, string)[] velden) =>
        new(merk, merk == DeviceBrand.Sessy ? DeviceType.Battery : DeviceType.Charger,
            velden.ToDictionary(v => v.Item1, v => v.Item2));

    [Theory]
    [InlineData("192.168.1.42")]
    [InlineData("10.0.0.7")]
    [InlineData("172.16.4.9")]
    [InlineData("alfen.local")]
    public async Task Een_alfen_op_een_thuisadres_wordt_vastgelegd_zonder_dat_de_server_belt(string host)
    {
        var connector = new AlfenConnector(new MagNietBellen(), NullLogger<AlfenConnector>.Instance);

        var r = await connector.ConnectAsync(Aanvraag(DeviceBrand.Alfen, ("host", host), ("password", "geheim")), default);

        Assert.True(r.Success);
        Assert.Equal(host, Assert.Single(r.Devices).ExternalId);
    }

    [Fact]
    public async Task Een_peblar_op_een_thuisadres_wordt_vastgelegd_zonder_dat_de_server_belt()
    {
        var connector = new PeblarConnector(new MagNietBellen(), NullLogger<PeblarConnector>.Instance);

        var r = await connector.ConnectAsync(Aanvraag(DeviceBrand.Peblar, ("host", "192.168.1.42"), ("token", "t")), default);

        Assert.True(r.Success);
        Assert.Equal(DeviceType.Charger, Assert.Single(r.Devices).Type);
    }

    [Fact]
    public async Task Een_sessy_op_een_thuisadres_wordt_vastgelegd_op_zijn_gebruikersnaam()
    {
        var connector = new SessyConnector(new MagNietBellen(), NullLogger<SessyConnector>.Instance);

        var r = await connector.ConnectAsync(
            Aanvraag(DeviceBrand.Sessy, ("host", "192.168.1.50"), ("username", "ABCD1234"), ("password", "p")), default);

        Assert.True(r.Success);
        Assert.Equal("ABCD1234", Assert.Single(r.Devices).ExternalId);
    }

    [Fact]
    public async Task Zonder_wachtwoord_blijft_het_een_foutmelding_ook_op_een_thuisadres()
    {
        var connector = new AlfenConnector(new MagNietBellen(), NullLogger<AlfenConnector>.Instance);

        var r = await connector.ConnectAsync(Aanvraag(DeviceBrand.Alfen, ("host", "192.168.1.42")), default);

        Assert.False(r.Success);
    }

    [Theory]
    [InlineData("wattzicht-postgres")]
    [InlineData("localhost.evil.nl.")]
    [InlineData("169.254.169.254")]
    [InlineData("metadata.internal")]
    public void Een_naam_of_adres_dat_naar_onze_eigen_omgeving_wijst_telt_niet_als_thuis_en_gaat_door_de_controle(string host)
    {
        // Hoeft niet te zijn: ThuisAdres.IsPrive(host) true of false. Wat telt is dat het nooit zonder
        // controle tot een server-aanroep kan leiden: óf de server belt het niet (thuis), óf
        // ServerAdres.Controleer wijst het af.
        var thuis = ThuisAdres.IsPrive(host);
        var toegestaan = ServerAdres.Controleer(host, out _);

        Assert.True(thuis || !toegestaan, $"{host} zou nu door de server gebeld kunnen worden");
    }
}
