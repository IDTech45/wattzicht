using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Wattzicht.Api.Connectors;

/// <summary>
/// Mag onze server dit adres bellen?
///
/// Bij Alfen, Peblar en Sessy vult de bewoner zelf een adres in en belt de server dat daarna, bij het
/// koppelen en elke vijf minuten bij het uitlezen. Zonder controle is dat een gat naar binnen: wie
/// zich aanmeldt (een bot ook) kon "wattzicht-postgres:5432", "172.17.0.1" of "169.254.169.254"
/// invullen en onze server laten rondkijken op het Docker-netwerk waar ook LaadCash, de databases en
/// het Dokploy-paneel hangen. De foutmelding verraadt dan welke dienst daar draait.
///
/// De regel: de server belt alleen openbare adressen. Een adres binnen iemands eigen huis kan onze
/// server toch nooit bereiken (dat leest de app van de bewoner uit), dus daar gaat niets mee verloren.
/// Twee lagen: een snelle controle op wat er is ingetypt (<see cref="Controleer"/>) en een controle op
/// het adres waar de naam werkelijk naartoe wijst, bij het verbinden (<see cref="VerbindAsync"/>), want
/// een naam die op het eigen netwerk uitkomt is precies hoe je de eerste controle omzeilt.
/// </summary>
public static partial class ServerAdres
{
    private static readonly string[] InterneAchtervoegsels =
    [
        ".local", ".lan", ".home", ".internal", ".intranet", ".docker", ".localdomain", ".corp", ".private",
        ".localhost", ".home.arpa", ".svc", ".cluster",
    ];

    [GeneratedRegex(@"^[A-Za-z0-9]([A-Za-z0-9\-]{0,61}[A-Za-z0-9])?(\.[A-Za-z0-9]([A-Za-z0-9\-]{0,61}[A-Za-z0-9])?)*$")]
    private static partial Regex HostnaamPatroon();

    /// <summary>
    /// Controleert wat de bewoner heeft ingetypt: <c>host</c> of <c>host:poort</c>, zonder schema, pad,
    /// inloggegevens of vraagteken.
    /// </summary>
    public static bool Controleer(string? invoer, out string? reden)
    {
        reden = null;
        var tekst = invoer?.Trim();
        if (string.IsNullOrEmpty(tekst))
        {
            reden = "Vul het adres van het apparaat in.";
            return false;
        }

        if (tekst.Length > 255 || tekst.Any(c => char.IsWhiteSpace(c) || c is '/' or '\\' or '?' or '#' or '@' or '%'))
        {
            reden = "Vul alleen het adres in, zonder https://, pad of inlogcode erachter.";
            return false;
        }

        if (!SplitsHostEnPoort(tekst, out var host, out var poortTekst))
        {
            reden = "Dit adres is niet geldig.";
            return false;
        }

        if (poortTekst is not null && !(int.TryParse(poortTekst, out var poort) && poort is >= 1 and <= 65535))
        {
            reden = "Dit poortnummer is niet geldig.";
            return false;
        }

        if (IPAddress.TryParse(host, out var ip))
        {
            if (!IsPubliekIp(ip))
            {
                reden = BinnenNetwerkTekst;
                return false;
            }

            return true;
        }

        // Een naam zonder punt is op een Docker-netwerk de naam van een andere container.
        if (!host.Contains('.') || !HostnaamPatroon().IsMatch(host) || host.EndsWith('.'))
        {
            reden = BinnenNetwerkTekst;
            return false;
        }

        var klein = host.ToLowerInvariant();
        if (InterneAchtervoegsels.Any(a => klein.EndsWith(a, StringComparison.Ordinal)))
        {
            reden = BinnenNetwerkTekst;
            return false;
        }

        return true;
    }

    public const string BinnenNetwerkTekst =
        "Dit adres staat binnen je eigen netwerk. Onze server kan daar niet bij: gebruik een adres dat van buitenaf "
        + "bereikbaar is, of laat de app het apparaat uitlezen terwijl je thuis bent.";

    private static bool SplitsHostEnPoort(string tekst, out string host, out string? poort)
    {
        host = tekst;
        poort = null;

        if (tekst.StartsWith('['))
        {
            var sluit = tekst.IndexOf(']');
            if (sluit < 0) return false;
            host = tekst[1..sluit];
            var rest = tekst[(sluit + 1)..];
            if (rest.Length == 0) return true;
            if (!rest.StartsWith(':')) return false;
            poort = rest[1..];
            return poort.Length > 0;
        }

        if (tekst.Count(c => c == ':') == 1)
        {
            var i = tekst.IndexOf(':');
            host = tekst[..i];
            poort = tekst[(i + 1)..];
            return host.Length > 0 && poort.Length > 0;
        }

        return true; // geen poort, of een kaal IPv6-adres
    }

    /// <summary>Is dit een adres op het openbare internet, en niet een van ons of van iemands thuisnetwerk?</summary>
    public static bool IsPubliekIp(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();

        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)
            || ip.Equals(IPAddress.None))
        {
            return false;
        }

        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            return b[0] switch
            {
                0 => false,                                  // dit netwerk
                10 => false,                                 // privé
                100 => !(b[1] >= 64 && b[1] <= 127),         // CGNAT, ook Tailscale
                127 => false,
                169 => b[1] != 254,                          // link-local, ook de cloud-metadata
                172 => !(b[1] >= 16 && b[1] <= 31),          // privé, en daar ligt ook de Docker-brug
                192 => !(b[1] == 168 || (b[1] == 0 && b[2] is 0 or 2) || (b[1] == 88 && b[2] == 99)),
                198 => !(b[1] is 18 or 19 || (b[1] == 51 && b[2] == 100)),
                203 => !(b[1] == 0 && b[2] == 113),
                >= 224 => false,                             // multicast en gereserveerd
                _ => true,
            };
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.IsIPv6UniqueLocal) return false;
            if ((b[0] & 0xFE) == 0xFC) return false;               // fc00::/7
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8) return false; // documentatie
            return true;
        }

        return false;
    }

    /// <summary>
    /// Verbinden voor een <c>SocketsHttpHandler</c>: de naam oplossen, elk adres controleren, en pas dan
    /// een verbinding maken met een adres dat we zelf hebben goedgekeurd. Zo valt ook een naam die pas
    /// na de eerste controle naar een intern adres gaat (DNS rebinding) of een doorverwijzing eruit.
    /// </summary>
    public static async ValueTask<Stream> VerbindAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var host = context.DnsEndPoint.Host;
        IPAddress[] adressen;
        if (IPAddress.TryParse(host, out var letterlijk))
        {
            adressen = [letterlijk];
        }
        else
        {
            adressen = await Dns.GetHostAddressesAsync(host, ct);
        }

        var toegestaan = adressen.Where(IsPubliekIp).ToArray();
        if (toegestaan.Length == 0 || toegestaan.Length != adressen.Length)
        {
            throw new HttpRequestException("Verbinding geweigerd: dit adres staat niet op het openbare internet.");
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(toegestaan, context.DnsEndPoint.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
