using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Wattzicht.Api.Data;
using Wattzicht.Shared;

namespace Wattzicht.Api.Services;

/// <summary>
/// Meerdere mensen in één woning: wie de eigenaar is, uitnodigingscodes, erbij komen en eruit gaan.
///
/// Staat hier en niet in de endpoints, zodat de regels met een test kunnen worden vastgelegd. De
/// belangrijkste: een woning heeft precies één eigenaar (de eerste die erin zat), en alleen die nodigt
/// uit en haalt mensen weg. Iedereen heeft altijd een woning: wie vertrekt of wordt weggehaald krijgt
/// een nieuwe lege, net als bij het aanmelden. Een gebruiker zonder woning is een ander soort fout.
/// </summary>
public static class HuishoudLeden
{
    /// <summary>Zo lang werkt een code. Lang genoeg om iemand te appen, kort genoeg om hem te laten verlopen.</summary>
    public static readonly TimeSpan Geldigheid = TimeSpan.FromDays(7);

    // Zonder I, L, O, 0 en 1: een code wordt overgetypt van een telefoon of voorgelezen aan tafel.
    private const string Alfabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    private const int Lengte = 8;

    public static string NieuweCode()
    {
        var tekens = new char[Lengte];
        for (var i = 0; i < Lengte; i++) tekens[i] = Alfabet[RandomNumberGenerator.GetInt32(Alfabet.Length)];
        return new string(tekens);
    }

    /// <summary>K7M29QXH wordt K7M2-9QXH.</summary>
    public static string Formatteer(string code) => code.Length == Lengte ? $"{code[..4]}-{code[4..]}" : code;

    /// <summary>
    /// Wat iemand intypt terugbrengen tot de code: hoofdletters, zonder streepje of spaties. Null als het
    /// geen code kan zijn, zodat er voor onzin niet eens in de database wordt gezocht.
    /// </summary>
    public static string? Normaliseer(string? invoer)
    {
        if (string.IsNullOrWhiteSpace(invoer)) return null;
        var schoon = new string(invoer.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        return schoon.Length == Lengte && schoon.All(c => Alfabet.Contains(c)) ? schoon : null;
    }

    public static string Hash(string genormaliseerdeCode) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(genormaliseerdeCode))).ToLowerInvariant();

    /// <summary>De bewoners van een woning, eigenaar eerst.</summary>
    public static async Task<List<User>> LedenAsync(AppDbContext db, Guid householdId, CancellationToken ct)
    {
        var leden = await db.Users.IgnoreQueryFilters()
            .Where(u => u.HouseholdId == householdId && u.Role == UserRole.Resident)
            .ToListAsync(ct);
        return leden.OrderBy(Sinds).ThenBy(u => u.Id).ToList();
    }

    public static DateTimeOffset Sinds(User u) => u.HouseholdSince ?? u.CreatedAt;

    public static User? Eigenaar(IReadOnlyList<User> leden) => leden.Count == 0 ? null : leden[0];

    /// <summary>
    /// Een nieuwe lege woning voor iemand die uit een huishouden gaat. Naam, installateur en plan zoals
    /// bij het aanmelden, zodat hij daarna gewoon een gebruiker is zoals elke andere.
    /// </summary>
    public static Household NieuweWoning(User gebruiker, DateTimeOffset nu)
    {
        var installerId = gebruiker.InstallerId;
        return new Household
        {
            Id = Guid.NewGuid(),
            Name = "Thuis",
            InstallerId = installerId,
            InstallerAccessGranted = false,
            InstallerAccessChangedAt = nu,
            Plan = Plans.Normaliseer(null),
            PlanChosenAt = nu,
            CreatedAt = nu,
        };
    }
}
