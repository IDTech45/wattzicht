using Microsoft.EntityFrameworkCore;
using Wattzicht.Api.Data;

namespace Wattzicht.Api.Services;

/// <summary>
/// Drie maanden Plus voor wie zijn LaadCash-account koppelt. Eén keer per woning, en alleen als er niemand al
/// voor Plus betaalt: een lopend abonnement blijft staan zoals het staat.
///
/// Zolang Plus dicht is geven we nog niets, want dan lopen de maanden weg terwijl alles al gratis is. Op de dag dat
/// Plus opengaat deelt <see cref="SubscriptionWorker"/> ze alsnog uit aan wie dan gekoppeld is.
/// </summary>
public sealed class LaadcashCadeau(
    AppDbContext db, SubscriptionWriter abonnementen, TimeProvider clock, EntitlementService entitlement)
{
    public const int Maanden = 3;

    public async Task<bool> GeefAsync(Guid woning, CancellationToken ct = default)
    {
        if (!entitlement.PlusEnabled) return false;

        var nu = clock.GetUtcNow();
        var rijen = await db.Subscriptions.IgnoreQueryFilters()
            .Where(s => s.HouseholdId == woning)
            .Select(s => new { s.Source, s.Status, s.EndsAt })
            .ToListAsync(ct);

        if (rijen.Any(r => r.Source == SubscriptionSource.Laadcash)) return false;
        if (rijen.Any(r => r.Source != SubscriptionSource.Trial
                           && r.Status is SubscriptionStatus.Active or SubscriptionStatus.Pending
                           && (r.EndsAt is null || r.EndsAt > nu))) return false;

        await abonnementen.StartAsync(woning, SubscriptionSource.Laadcash, nu.AddMonths(Maanden) - nu, ct: ct);
        return true;
    }
}
