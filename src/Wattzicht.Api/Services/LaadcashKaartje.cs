using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Wattzicht.Api.Services;

/// <summary>
/// Het kaartje waarmee een bewoner zijn bestaande LaadCash-account aan deze woning hangt.
///
/// Ondertekend met het gedeelde geheim, zodat LaadCash weet dat de woning echt van degene is die op de knop drukte.
/// LaadCash leest hem met zijn eigen code (WattzichtKaartje); een vaste waarde in de tests aan beide kanten bewaakt
/// dat de vorm gelijk blijft. De inhoud staat achter het hekje van de link, dus in geen enkel serverlog.
/// </summary>
public static class LaadcashKaartje
{
    public static readonly TimeSpan Geldig = TimeSpan.FromMinutes(15);

    private sealed record Ruw(Guid Home, string Naam, string Email, long Exp);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Maak(Guid woning, string naam, string email, DateTimeOffset verloopt, string geheim)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Ruw(woning, naam, email, verloopt.ToUnixTimeSeconds()), Json);
        var lading = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var handtekening = HMACSHA256.HashData(Encoding.UTF8.GetBytes(geheim), Encoding.ASCII.GetBytes("wattzicht-koppelen:" + lading));
        return lading + "." + Convert.ToHexString(handtekening).ToLowerInvariant();
    }
}
