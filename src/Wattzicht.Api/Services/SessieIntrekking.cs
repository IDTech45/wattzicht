using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Wattzicht.Api.Data;

namespace Wattzicht.Api.Services;

/// <summary>
/// Is dit token nog van een lopende sessie?
///
/// Een token is zeven dagen geldig en wordt bij het openen van de app vernieuwd. Zonder controle op de
/// gebruiker zelf betekent dat: één keer binnen is voor altijd binnen, ook als het wachtwoord intussen
/// is gewijzigd of het account is overgenomen. Het token draagt daarom de generatie van de gebruiker
/// (<see cref="User.TokenGeneration"/>); wie die ophoogt, zet alle bestaande tokens buiten.
///
/// De generatie komt uit de database, maar niet bij elk verzoek: dertig seconden in het geheugen houden
/// is genoeg om een ingetrokken token binnen een halve minuut af te wijzen, en voorkomt een vraag per
/// aanroep. In dit proces wordt de waarde direct vergeten bij het ophogen (<see cref="Vergeten"/>).
/// </summary>
public sealed class SessieIntrekking(IServiceScopeFactory scopes, IMemoryCache cache)
{
    public static readonly TimeSpan Cachetijd = TimeSpan.FromSeconds(30);

    private static string Sleutel(Guid gebruiker) => $"sessiegen:{gebruiker:N}";

    /// <summary>Klopt de generatie in het token met die van de gebruiker, en bestaat hij nog?</summary>
    public async Task<bool> IsGeldigAsync(Guid gebruiker, int generatie, CancellationToken ct = default)
    {
        if (gebruiker == Guid.Empty) return false;

        var actueel = await cache.GetOrCreateAsync(Sleutel(gebruiker), async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = Cachetijd;
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            return await db.Users.IgnoreQueryFilters()
                .Where(u => u.Id == gebruiker)
                .Select(u => (int?)u.TokenGeneration)
                .FirstOrDefaultAsync(ct);
        });

        return actueel is { } gen && gen == generatie;
    }

    /// <summary>Gooit de bewaarde generatie weg, zodat de volgende controle de database leest.</summary>
    public void Vergeten(Guid gebruiker) => cache.Remove(Sleutel(gebruiker));
}
