using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Wattzicht.Api.Data;
using Wattzicht.Api.Endpoints;
using Wattzicht.Api.Services;

namespace Wattzicht.Api.Tests;

/// <summary>
/// De meldingen van Apple en Google komen binnen op een openbaar adres, zonder dat we controleren wie
/// ze stuurt. Wie een transactienummer kende kon een "verlengd tot 2099" sturen en Plus houden zonder
/// te betalen (Plus gaat open op 1 januari 2027), of andermans abonnement stoppen. Een melding is
/// daarom alleen een aanleiding om bij de store na te vragen; de einddatum komt uit het antwoord van
/// de store en nooit uit de melding.
///
/// En één aankoop hoort bij één woning: het nummer staat op de telefoon van wie hem kocht.
/// </summary>
public sealed class StoreMeldingTests
{
    private static readonly DateTimeOffset Nu = new(2027, 1, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Installateur = Guid.NewGuid();
    private static readonly Guid Woning = Guid.NewGuid();
    private static readonly Guid AndereWoning = Guid.NewGuid();
    private const string Nummer = "2000000999999";

    private readonly string _dbNaam = Guid.NewGuid().ToString();
    private readonly FakeTimeProvider _klok = new(Nu);

    public StoreMeldingTests()
    {
        using var db = Db();
        db.Installers.Add(new Installer
        {
            Id = Installateur, Name = "Triple Energie", Slug = "triple-energie", ApprovedAt = Nu, CreatedAt = Nu,
        });
        foreach (var id in new[] { Woning, AndereWoning })
        {
            db.Households.Add(new Household { Id = id, Name = "Thuis", InstallerId = Installateur, CreatedAt = Nu });
        }

        db.Subscriptions.Add(new Subscription
        {
            Id = Guid.NewGuid(), HouseholdId = Woning, Source = SubscriptionSource.Apple, ExternalId = Nummer,
            Status = SubscriptionStatus.Active, StartsAt = Nu.AddDays(-10), EndsAt = Nu.AddDays(20), CreatedAt = Nu,
        });
        db.SaveChanges();
    }

    private AppDbContext Db() => new(
        new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_dbNaam).Options, TenantContext.System);

    private sealed class NepStore(StoreReceipt antwoord, bool ingesteld = true) : IStoreVerifier
    {
        public string Platform => "apple";
        public bool Configured => ingesteld;
        public int Aanroepen { get; private set; }

        public Task<StoreReceipt> VerifyAsync(string receipt, CancellationToken ct = default)
        {
            Aanroepen++;
            return Task.FromResult(antwoord);
        }
    }

    private async Task Meld(IStoreVerifier store, string type)
    {
        await using var db = Db();
        await SubscriptionEndpoints.VerwerkMeldingAsync(
            db, [store], new SubscriptionWriter(db, _klok, NullLogger<SubscriptionWriter>.Instance), _klok,
            NullLogger.Instance, "apple", Nummer, type, CancellationToken.None);
    }

    private async Task<Subscription> Rij()
    {
        await using var db = Db();
        return await db.Subscriptions.SingleAsync(s => s.HouseholdId == Woning);
    }

    private static StoreReceipt Loopt(DateTimeOffset tot) => new(true, StoreProducts.Monthly, Nummer, tot, null);
    private static StoreReceipt Afgelopen => new(false, null, null, null, "Dit abonnement is bij Apple niet meer geldig.");
    private static StoreReceipt Storing => new(false, null, null, null, "De controle bij Apple lukte niet.", Technisch: true);

    [Fact]
    public async Task Een_verlenging_neemt_de_einddatum_van_de_store_over()
    {
        await Meld(new NepStore(Loopt(Nu.AddDays(51))), "DID_RENEW");

        var rij = await Rij();
        Assert.Equal(SubscriptionStatus.Active, rij.Status);
        Assert.Equal(Nu.AddDays(51), rij.EndsAt);
    }

    [Fact]
    public async Task Een_nagemaakte_verlenging_geeft_geen_Plus_als_de_store_zegt_dat_het_voorbij_is()
    {
        // De melding beweert "verlengd"; de store zegt dat het abonnement is afgelopen.
        await Meld(new NepStore(Afgelopen), "DID_RENEW");

        var rij = await Rij();
        Assert.Equal(Nu.AddDays(20), rij.EndsAt);   // niet verlengd
    }

    [Fact]
    public async Task Een_nagemaakte_opzegging_stopt_geen_lopend_abonnement()
    {
        // Iemand die het nummer kent stuurt "EXPIRED"; de store zegt dat het gewoon loopt.
        await Meld(new NepStore(Loopt(Nu.AddDays(20))), "EXPIRED");

        var rij = await Rij();
        Assert.Equal(SubscriptionStatus.Active, rij.Status);
        Assert.Equal(Nu.AddDays(20), rij.EndsAt);
    }

    [Fact]
    public async Task Een_echte_opzegging_stopt_het_abonnement()
    {
        await Meld(new NepStore(Afgelopen), "EXPIRED");

        Assert.Equal(SubscriptionStatus.Cancelled, (await Rij()).Status);
    }

    [Theory]
    [InlineData("EXPIRED")]
    [InlineData("DID_RENEW")]
    public async Task Is_de_store_niet_te_bereiken_dan_verandert_er_niets(string type)
    {
        await Meld(new NepStore(Storing), type);

        var rij = await Rij();
        Assert.Equal(SubscriptionStatus.Active, rij.Status);
        Assert.Equal(Nu.AddDays(20), rij.EndsAt);
    }

    [Fact]
    public async Task Is_de_store_op_de_server_niet_ingesteld_dan_doet_een_melding_niets()
    {
        var store = new NepStore(Loopt(Nu.AddYears(70)), ingesteld: false);

        await Meld(store, "DID_RENEW");

        Assert.Equal(0, store.Aanroepen);
        Assert.Equal(Nu.AddDays(20), (await Rij()).EndsAt);
    }

    [Fact]
    public async Task Een_melding_van_een_ander_type_roept_de_store_niet_aan()
    {
        var store = new NepStore(Loopt(Nu.AddDays(99)));

        await Meld(store, "TEST");

        Assert.Equal(0, store.Aanroepen);
    }

    // ---- Eén aankoop, één woning -----------------------------------------

    private Task<SubscriptionChange> Start(Guid woning) =>
        Dienst().StartAsync(woning, SubscriptionSource.Apple, TimeSpan.FromDays(30), Nummer);

    private SubscriptionWriter Dienst() => new(Db(), _klok, NullLogger<SubscriptionWriter>.Instance);

    [Fact]
    public async Task Dezelfde_aankoop_kan_niet_op_een_tweede_woning_worden_gezet()
    {
        await Assert.ThrowsAsync<AankoopAlInGebruikException>(() => Start(AndereWoning));

        await using var db = Db();
        Assert.Equal(0, await db.Subscriptions.CountAsync(s => s.HouseholdId == AndereWoning));
    }

    [Fact]
    public async Task Dezelfde_woning_mag_de_aankoop_opnieuw_aanbieden()
    {
        var wissel = await Start(Woning);

        Assert.Equal(SubscriptionStatus.Active, wissel.Subscription.Status);
    }

    [Fact]
    public async Task Is_de_aankoop_bij_de_andere_woning_afgelopen_dan_mag_het_nummer_naar_een_nieuw_account()
    {
        await using (var db = Db())
        {
            var rij = await db.Subscriptions.SingleAsync(s => s.HouseholdId == Woning);
            rij.Status = SubscriptionStatus.Expired;
            rij.EndsAt = Nu.AddDays(-1);
            await db.SaveChangesAsync();
        }

        var wissel = await Start(AndereWoning);

        Assert.Equal(AndereWoning, wissel.Subscription.HouseholdId);
    }

    [Fact]
    public async Task Een_nummer_van_een_proefperiode_of_installateur_valt_niet_onder_deze_regel()
    {
        var wissel = await Dienst().StartAsync(AndereWoning, SubscriptionSource.Trial, TimeSpan.FromDays(7), null);

        Assert.Equal(AndereWoning, wissel.Subscription.HouseholdId);
    }
}
