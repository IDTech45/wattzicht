using Wattzicht.Shared;

namespace Wattzicht.Api.Connectors;

/// <summary>Geeft per merk de juiste connector. Merken zonder connector (Deye) geven <c>null</c>.</summary>
public sealed class ConnectorRegistry
{
    private readonly IReadOnlyDictionary<DeviceBrand, IDeviceConnector> _connectors;

    public ConnectorRegistry(IEnumerable<IDeviceConnector> connectors)
    {
        _connectors = connectors.ToDictionary(c => c.Brand);
    }

    /// <summary>Merken die nu gekoppeld kunnen worden.</summary>
    public IReadOnlyCollection<DeviceBrand> SupportedBrands => _connectors.Keys.ToArray();

    public bool IsSupported(DeviceBrand brand) => _connectors.ContainsKey(brand);

    public IDeviceConnector? Get(DeviceBrand brand) =>
        _connectors.TryGetValue(brand, out var connector) ? connector : null;

    /// <summary>Als <see cref="Get"/>, maar gooit een duidelijke fout als het merk nog niet ondersteund wordt.</summary>
    public IDeviceConnector GetRequired(DeviceBrand brand) =>
        Get(brand) ?? throw new ConnectorException($"Merk {brand} wordt nog niet ondersteund.");
}

/// <summary>DI-registratie van alle connectors.</summary>
public static class ConnectorServiceCollectionExtensions
{
    /// <summary>
    /// De handler voor merken waarvan de bewoner het adres zelf invult. Verbindt alleen met openbare
    /// adressen (zie <see cref="ServerAdres"/>) en volgt geen doorverwijzingen, want een doorverwijzing is
    /// de eenvoudigste weg om van een openbaar adres alsnog naar een intern adres te komen.
    /// </summary>
    internal static SocketsHttpHandler MaakAdresHandler(bool zelfondertekend)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = ServerAdres.VerbindAsync,
            AllowAutoRedirect = false,
            UseProxy = false,
        };

        // Een laadpaal draagt een zelfondertekend certificaat op een IP-adres. Daar valt niets aan te
        // controleren, dus alleen voor Alfen zetten we de controle uit. Dat kan nu zonder zorg: het
        // adres is hierboven al beperkt tot het openbare internet.
        if (zelfondertekend)
        {
            handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        }

        return handler;
    }

    public static IServiceCollection AddDeviceConnectors(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpClient(GrowattConnector.HttpClientName, client =>
        {
            var baseUrl = configuration["Connectors:Growatt:BaseUrl"] ?? GrowattConnector.DefaultBaseUrl;
            client.BaseAddress = new Uri(baseUrl);
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Wattzicht/0.1");
        });

        // Sessy, Alfen en Peblar: het adres typt de bewoner zelf in. Alle drie gaan via ServerAdres, dat
        // alleen openbare adressen doorlaat en geen doorverwijzingen volgt.
        services.AddHttpClient(SessyConnector.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Wattzicht/0.1");
        }).ConfigurePrimaryHttpMessageHandler(() => MaakAdresHandler(zelfondertekend: false));

        // Een laadpaal draagt een zelfondertekend certificaat op een IP-adres. Daar valt niets aan te
        // controleren, dus voor deze ene client zetten we de controle uit. Dat mag hier: het verkeer
        // blijft binnen het huis en de app praat rechtstreeks met de paal.
        services.AddHttpClient(AlfenConnector.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Wattzicht/0.1");
        }).ConfigurePrimaryHttpMessageHandler(() => MaakAdresHandler(zelfondertekend: true));

        services.AddHttpClient(EnphaseConnector.HttpClientName, client =>
        {
            var baseUrl = configuration["Connectors:Enphase:BaseUrl"] ?? EnphaseConnector.DefaultBaseUrl;
            client.BaseAddress = new Uri(baseUrl);
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Wattzicht/0.1");
        });

        services.AddHttpClient(ZaptecConnector.HttpClientName, client =>
        {
            var baseUrl = configuration["Connectors:Zaptec:BaseUrl"] ?? ZaptecConnector.DefaultBaseUrl;
            client.BaseAddress = new Uri(baseUrl);
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Wattzicht/0.1");
        });

        // Een Peblar praat http op een privéadres in huis, dus hier geen basis-URL en geen
        // certificaatgedoe: het adres komt per koppeling mee. Korte tijdslimiet, want een paal die
        // uit staat hoort de app niet twintig tellen op te houden.
        services.AddHttpClient(PeblarConnector.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(8);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Wattzicht/0.1");
        }).ConfigurePrimaryHttpMessageHandler(() => MaakAdresHandler(zelfondertekend: false));

        services.AddHttpClient(EaseeConnector.HttpClientName, client =>
        {
            var baseUrl = configuration["Connectors:Easee:BaseUrl"] ?? EaseeConnector.DefaultBaseUrl;
            client.BaseAddress = new Uri(baseUrl);
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Wattzicht/0.1");
        });

        services.AddHttpClient(SolaxConnector.HttpClientName, client =>
        {
            var baseUrl = configuration["Connectors:Solax:BaseUrl"] ?? SolaxConnector.DefaultBaseUrl;
            client.BaseAddress = new Uri(baseUrl);
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Wattzicht/0.1");
        });

        services.AddHttpClient(SolarEdgeConnector.HttpClientName, client =>
        {
            var baseUrl = configuration["Connectors:SolarEdge:BaseUrl"] ?? SolarEdgeConnector.DefaultBaseUrl;
            client.BaseAddress = new Uri(baseUrl);
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Wattzicht/0.1");
        });

        services.AddSingleton<IDeviceConnector, GrowattConnector>();
        services.AddSingleton<IDeviceConnector, SolarEdgeConnector>();
        services.AddSingleton<IDeviceConnector, SolaxConnector>();
        services.AddSingleton<IDeviceConnector, SessyConnector>();
        services.AddSingleton<IDeviceConnector, AlfenConnector>();
        services.AddSingleton<IDeviceConnector, ZaptecConnector>();
        services.AddSingleton<IDeviceConnector, PeblarConnector>();
        services.AddSingleton<IDeviceConnector, EaseeConnector>();
        services.AddSingleton<IDeviceConnector, HomeWizardConnector>();
        services.AddSingleton(new EnphaseOptions(
            configuration["Connectors:Enphase:ClientId"],
            configuration["Connectors:Enphase:ClientSecret"],
            configuration["Connectors:Enphase:ApiKey"],
            // Het gratis plan "Watt" geeft 1.000 aanroepen per maand voor de hele app, niet per
            // woning. Hoger zetten mag zodra er een betaald plan achter zit.
            configuration.GetValue("Connectors:Enphase:MaxPerMaand", 1000)));
        services.AddSingleton<IDeviceConnector, EnphaseConnector>();
        services.AddSingleton<IDeviceConnector, DemoConnector>();
        services.AddSingleton<ConnectorRegistry>();

        return services;
    }
}
