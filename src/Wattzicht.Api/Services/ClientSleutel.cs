using System.Net;
using System.Net.Sockets;

namespace Wattzicht.Api.Services;

/// <summary>
/// De sleutel waarop we een bezoeker tellen voor de begrenzing.
///
/// Voor IPv4 is dat het adres zelf. Voor IPv6 het /64-blok: één aansluiting krijgt van de provider
/// een heel blok van 2^64 adressen en kan bij elk verzoek een ander adres uit dat blok nemen. Telden
/// we per adres, dan kwam zo'n bezoeker nooit aan de limiet.
/// </summary>
public static class ClientSleutel
{
    public static string Van(IPAddress? adres)
    {
        if (adres is null) return "onbekend";
        if (adres.IsIPv4MappedToIPv6) adres = adres.MapToIPv4();
        if (adres.AddressFamily != AddressFamily.InterNetworkV6) return adres.ToString();

        var bytes = adres.GetAddressBytes();
        return $"{Convert.ToHexString(bytes, 0, 8)}::/64";
    }
}
