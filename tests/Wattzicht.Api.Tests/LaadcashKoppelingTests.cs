using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Wattzicht.Api.Data;
using Wattzicht.Api.Services;
using Wattzicht.Api.Tests.Connectors;
using Wattzicht.Shared;

namespace Wattzicht.Api.Tests;

/// <summary>Een bestaand LaadCash-account aan een woning hangen, en wat er daarna op het scherm komt.</summary>
public sealed class LaadcashKoppelingTests
{
    private const string Geheim = "een-lang-gedeeld-geheim-voor-de-test";
    private static readonly Guid Woning = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly DateTimeOffset Nu = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    private readonly string _dbNaam = Guid.NewGuid().ToString();
    private readonly FakeTimeProvider _klok = new(Nu);

    private AppDbContext Db() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_dbNaam).Options, TenantContext.System);

    private static IConfiguration Config(string? geheim = Geheim) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Laadcash:SharedSecret"] = geheim, ["Laadcash:ApiBase"] = "https://api.laadcash.nl",
        }).Build();

    private async Task ZetWoningAsync(Action<Household>? extra = null)
    {
        await using var db = Db();
        var woning = new Household { Id = Woning, Name = "Familie Jansen" };
        extra?.Invoke(woning);
        db.Households.Add(woning);
        await db.SaveChangesAsync();
    }

    private LaadcashPromotie Promotie(AppDbContext db, string? geheim = Geheim) => new(db, _klok, Config(geheim));

    private LaadcashLaaddata Laaddata(FakeVendor vendor) =>
        new(vendor.Factory(), Config(), _klok, NullLogger<LaadcashLaaddata>.Instance);

    // ---- het kaartje ----

    [Fact]
    public void De_vorm_ligt_vast_want_laadcash_leest_hem_met_zijn_eigen_code() =>
        // Dezelfde waarde staat in WattzichtKaartjeTests van LaadCash.
        Assert.Equal(
            "eyJob21lIjoiMTExMTExMTEtMjIyMi0zMzMzLTQ0NDQtNTU1NTU1NTU1NTU1IiwibmFhbSI6IkZhbWlsaWUgSmFuc2VuIiwiZW1haWwiOiJqYW5zZW5Adm9vcmJlZWxkLm5sIiwiZXhwIjoxNzk4NzE5MzAwfQ.abd5a9219701586071e9f8883578da99e725079eb6c122edd89d7813ec06d518",
            LaadcashKaartje.Maak(Woning, "Familie Jansen", "jansen@voorbeeld.nl", Nu.AddMinutes(15), Geheim));

    [Fact]
    public async Task De_link_zet_het_kaartje_achter_het_hekje()
    {
        await ZetWoningAsync();
        await using var db = Db();
        var link = await Promotie(db).KoppelLinkAsync(Woning, "jansen@voorbeeld.nl");
        Assert.StartsWith("https://laadcash.nl/app/wattzicht#t=", link);
        Assert.Empty(new Uri(link!).Query);
    }

    [Fact]
    public async Task Zonder_geheim_is_er_geen_link_en_geen_knop()
    {
        await ZetWoningAsync();
        await using var db = Db();
        Assert.Null(await Promotie(db, geheim: null).KoppelLinkAsync(Woning, "x@y.nl"));
        Assert.False((await Promotie(db, geheim: null).VoorWoningAsync(Woning)).KanKoppelen);
    }

    [Fact]
    public async Task Koppelen_kan_ook_zonder_laadpaal_en_na_niet_meer_tonen_maar_niet_twee_keer()
    {
        await ZetWoningAsync(w => w.LaadcashOptOut = true);
        await using var db = Db();
        var promo = await Promotie(db).VoorWoningAsync(Woning);
        Assert.False(promo.Show);
        Assert.True(promo.KanKoppelen);

        (await db.Households.IgnoreQueryFilters().SingleAsync()).LaadcashLinkedAt = Nu;
        await db.SaveChangesAsync();
        Assert.False((await Promotie(db).VoorWoningAsync(Woning)).KanKoppelen);
    }

    // ---- de vergoeding ----

    [Fact]
    public async Task De_vergoeding_komt_op_de_tegel()
    {
        await ZetWoningAsync(w => w.LaadcashLinkedAt = Nu.AddDays(-30));
        var vendor = new FakeVendor().Json("wattzicht/opbrengst", """{ "gekoppeld": true, "kwh": 2600.5, "verwachtEur": 180.65, "uitbetaaldEur": 40.10 }""");
        await using var db = Db();
        var woning = await db.Households.IgnoreQueryFilters().SingleAsync();

        await Laaddata(vendor).HaalOpbrengstAsync(woning, default);
        await db.SaveChangesAsync();

        Assert.Equal(Geheim, Assert.Single(vendor.Requests).Headers["X-Laadcash-Secret"]);
        var promo = await Promotie(db).VoorWoningAsync(Woning);
        Assert.Equal(180.65m, promo.EarnedThisYearEur);
        Assert.Equal(40.10m, promo.PaidEur);
        Assert.Equal("Ongeveer € 181 bij de ERE-prijs van nu, waarvan € 40 al uitbetaald.", promo.Body);
    }

    [Fact]
    public async Task Losgemaakt_bij_laadcash_laat_hier_ook_los_en_nodigt_niet_opnieuw_uit()
    {
        await ZetWoningAsync(w => { w.LaadcashLinkedAt = Nu.AddDays(-30); w.LaadcashVerwachtEur = 100; });
        var vendor = new FakeVendor().Json("wattzicht/opbrengst", """{ "gekoppeld": false, "verwachtEur": 0, "uitbetaaldEur": 0 }""");
        await using var db = Db();
        var woning = await db.Households.IgnoreQueryFilters().SingleAsync();

        await Laaddata(vendor).HaalOpbrengstAsync(woning, default);
        Assert.Null(woning.LaadcashLinkedAt);
        Assert.Null(woning.LaadcashVerwachtEur);
        Assert.True(woning.LaadcashOptOut);
    }

    [Theory]
    [InlineData("""{ "gekoppeld": false, "verwachtEur": 0, "uitbetaaldEur": 0 }""")] // net gekoppeld: de melding was sneller
    [InlineData("""{ "message": "oude server" }""")]
    public async Task Een_twijfelachtig_antwoord_verandert_niets(string json)
    {
        await ZetWoningAsync(w => { w.LaadcashLinkedAt = Nu.AddMinutes(-5); w.LaadcashVerwachtEur = 100; });
        await using var db = Db();
        var woning = await db.Households.IgnoreQueryFilters().SingleAsync();
        await Laaddata(new FakeVendor().Json("wattzicht/opbrengst", json)).HaalOpbrengstAsync(woning, default);
        Assert.NotNull(woning.LaadcashLinkedAt);
        Assert.Equal(100, woning.LaadcashVerwachtEur);
    }

    // ---- de prijs ----

    [Fact]
    public async Task De_prijs_komt_van_laadcash_en_wordt_een_halve_dag_onthouden()
    {
        var vendor = new FakeVendor().Json("public/settings", """{ "commissionPct": 13.00, "ereMiddenPerKwh": 0.07984656 }""");
        var tarief = new LaadcashTarief(vendor.Factory(), Config(), _klok, NullLogger<LaadcashTarief>.Instance);
        Assert.Equal(0.0695m, await tarief.PerKwhAsync());
        await tarief.PerKwhAsync();
        Assert.Single(vendor.Requests);

        _klok.Advance(TimeSpan.FromHours(13));
        await tarief.PerKwhAsync();
        Assert.Equal(2, vendor.Requests.Count);
    }

    [Theory]
    [InlineData("""{ "commissionPct": 13, "ereMiddenPerKwh": 0 }""")]
    [InlineData("""{ "commissionPct": 13, "ereMiddenPerKwh": 7.98 }""")]
    [InlineData("""{ "iets": "anders" }""")]
    public async Task Een_onzinnige_prijs_nemen_we_niet_over(string json)
    {
        var tarief = new LaadcashTarief(
            new FakeVendor().Json("public/settings", json).Factory(), Config(), _klok, NullLogger<LaadcashTarief>.Instance);
        Assert.Equal(LaadcashTarief.TerugvalPerKwh, await tarief.PerKwhAsync());
    }

    // ---- het cadeau ----

    [Fact]
    public async Task Drie_maanden_plus_en_maar_een_keer()
    {
        await ZetWoningAsync();
        await using var db = Db();
        Assert.True(await Cadeau(db).GeefAsync(Woning));
        var rij = await db.Subscriptions.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(SubscriptionSource.Laadcash, rij.Source);
        Assert.Equal(Nu.AddMonths(3), rij.EndsAt);

        _klok.Advance(TimeSpan.FromDays(200));
        Assert.False(await Cadeau(db).GeefAsync(Woning));
    }

    [Theory]
    [InlineData(SubscriptionSource.Installer, false)]
    [InlineData(SubscriptionSource.Apple, false)]
    [InlineData(SubscriptionSource.Trial, true)]
    public async Task Een_betaald_abonnement_blijft_staan(string bron, bool cadeau)
    {
        await ZetWoningAsync();
        await using var db = Db();
        db.Subscriptions.Add(new Subscription
        {
            Id = Guid.NewGuid(), HouseholdId = Woning, Source = bron, Status = SubscriptionStatus.Active,
            StartsAt = Nu.AddDays(-2), EndsAt = Nu.AddDays(200), CreatedAt = Nu.AddDays(-2),
        });
        await db.SaveChangesAsync();
        Assert.Equal(cadeau, await Cadeau(db).GeefAsync(Woning));
    }

    [Fact]
    public async Task Zolang_Plus_dicht_is_bewaren_we_het_cadeau()
    {
        await ZetWoningAsync();
        await using var db = Db();
        Assert.False(await Cadeau(db, plusAan: false).GeefAsync(Woning));
        Assert.Empty(await db.Subscriptions.IgnoreQueryFilters().ToListAsync());
    }

    private LaadcashCadeau Cadeau(AppDbContext db, bool plusAan = true) =>
        new(db, new SubscriptionWriter(db, _klok, NullLogger<SubscriptionWriter>.Instance), _klok,
            new EntitlementService(db, _klok, new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Plus:Enabled"] = plusAan ? "true" : "false" }).Build()));

    // ---- de kans voor de installateur ----

    [Fact]
    public void De_installateur_ziet_de_kans_alleen_met_een_bedrag()
    {
        var ok = new PerformanceDto(PerformanceStatus.Ok, 100, 0, 0, "ok");
        var tarief = new TariffRates(0.30m, 0.05m, 0.10m);
        Assert.DoesNotContain(InsightsCalculator.Opportunities([], false, true, false, tarief, ok), o => o.Kind == OpportunityKind.Laadcash);
        var kans = Assert.Single(InsightsCalculator.Opportunities([], false, true, false, tarief, ok, 170m), o => o.Kind == OpportunityKind.Laadcash);
        Assert.Equal(170m, kans.YearValueEur);
    }
}
