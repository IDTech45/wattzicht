using Microsoft.EntityFrameworkCore;
using Wattzicht.Api.Data;

namespace Wattzicht.Api.Services;

/// <summary>
/// Drie maanden Plus voor wie zijn LaadCash-account koppelt. Eén keer per woning, en alleen als er niemand al
/// voor Plus betaalt: een lopend abonnement blijft staan zoals het staat.
/// </summary>
public sealed class LaadcashCadeau(AppDbContext db, SubscriptionWriter abonnementen, TimeProvider clock)
{
    public const int Maanden = 3;

    public async Task<bool> GeefAsync(Guid woning, CancellationToken ct = default)
    {
        var nu = clock.GetUtcNow();
        var rijen = await db.Subscriptions.IgnoreQueryFilters()
            .Where(s => s.HouseholdId == woning)
            .Select(s => new { s.Source, s.Status, s.EndsAt })
            .ToListAsync(ct);

        if (rijen.Any(r => r.Source == SubscriptionSource.Laadcash)) return false;
        if (rijen.Any(r => r.Source != SubscriptionSource.Trial
                           && r.Status is SubscriptionStatus.Active or SubscriptionStatus.Pending
                           && (r.EndsAt is null || r.EndsAt > nu))) return false;

        // Zolang Plus nog niet open is valt er niets cadeau te krijgen; de drie maanden tellen dus vanaf dan.
        var start = nu > EntitlementService.PlusOpenVanaf ? nu : EntitlementService.PlusOpenVanaf;
        await abonnementen.StartAsync(woning, SubscriptionSource.Laadcash, start.AddMonths(Maanden) - nu, ct: ct);
        return true;
    }
}
