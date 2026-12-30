using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Wattzicht.Api.Data;
using Wattzicht.Api.Endpoints;
using Wattzicht.Api.Services;
using Wattzicht.Shared;

namespace Wattzicht.Api.Tests;

/// <summary>
/// Meerdere mensen in één woning.
///
/// De regels die hier vastliggen zijn vooral die waar iets kan worden kwijtgeraakt of weggegeven: alleen
/// de eigenaar nodigt uit en haalt mensen weg, een code werkt één keer en een week, wie erbij komt raakt
/// zijn eigen woning niet kwijt als daar echte apparaten in staan, en "verwijder mijn account" van een lid
/// haalt niet de hele woning weg.
/// </summary>
public sealed class HuishoudLedenTests
{
    private static readonly DateTimeOffset Nu = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Installateur = Guid.NewGuid();

    private readonly string _dbNaam = Guid.NewGuid().ToString();
    private readonly FakeTimeProvider _klok = new(Nu);
    private readonly TokenService _tokens = new(new JwtOptions { Secret = new string('x', 40) }, TimeProvider.System);

    public HuishoudLedenTests()
    {
        using var db = Db();
        db.Installers.Add(new Installer { Id = Installateur, Name = "Triple", Slug = "triple", ApprovedAt = Nu, CreatedAt = Nu });
        db.SaveChanges();
    }

    private SessieIntrekking Intrekking()
    {
        var diensten = new ServiceCollection()
            .AddScoped(_ => Db())
            .BuildServiceProvider();
        return new SessieIntrekking(diensten.GetRequiredService<IServiceScopeFactory>(), _cache);
    }

    private readonly IMemoryCache _cache = new MemoryCache(new MemoryCacheOptions());

    private AppDbContext Db() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_dbNaam).Options, TenantContext.System);

    private static async Task<User> Gebruiker(AppDbContext db, string email, DateTimeOffset? aangemaakt = null, string woning = "Thuis")
    {
        var huis = new Household
        {
            Id = Guid.NewGuid(), Name = woning, InstallerId = Installateur, Plan = Plans.ViaInstaller,
            CreatedAt = aangemaakt ?? Nu, PlanChosenAt = aangemaakt ?? Nu, InstallerAccessChangedAt = aangemaakt ?? Nu,
        };
        var user = new User
        {
            Id = Guid.NewGuid(), Email = email, PasswordHash = "x", Role = UserRole.Resident,
            HouseholdId = huis.Id, InstallerId = Installateur, CreatedAt = aangemaakt ?? Nu,
        };
        db.Households.Add(huis);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private static HttpContext Als(User u)
    {
        var claims = new List<Claim> { new("sub", u.Id.ToString()) };
        if (u.HouseholdId is { } h) claims.Add(new Claim(WattzichtClaims.HouseholdId, h.ToString()));
        return new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) };
    }

    private static int Status(IResult r) => ((IStatusCodeHttpResult)r).StatusCode ?? 200;
    private static T Waarde<T>(IResult r) => (T)((IValueHttpResult)r).Value!;

    /// <summary>De gebruiker zoals hij nu in de database staat: na het deelnemen heeft hij een ander token dan zijn oude object.</summary>
    private async Task<User> Vers(User u)
    {
        await using var db = Db();
        return await db.Users.FirstAsync(x => x.Id == u.Id);
    }

    private async Task<string> Code(User eigenaar)
    {
        await using var db = Db();
        var r = await HuishoudLedenEndpoints.UitnodigenAsync(Als(eigenaar), db, _klok, default);
        Assert.Equal(200, Status(r));
        return Waarde<UitnodigingDto>(r).Code;
    }

    private async Task<IResult> Accepteer(User wie, string? code)
    {
        await using var db = Db();
        return await HuishoudLedenEndpoints.AccepterenAsync(new UitnodigingAccepterenRequest(code), Als(wie), db, _klok, _tokens, Intrekking(), default);
    }

    [Fact]
    public void Een_code_wordt_overgetypt_dus_hoofdletters_streepje_en_spaties_maken_niet_uit()
    {
        Assert.Equal("K7M29QXH", HuishoudLeden.Normaliseer("k7m2-9qxh"));
        Assert.Equal("K7M29QXH", HuishoudLeden.Normaliseer("  K7M2 9QXH "));
        Assert.Equal("K7M2-9QXH", HuishoudLeden.Formatteer("K7M29QXH"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("K7M2")]
    [InlineData("K7M2-9QXH-1")]
    [InlineData("O0O0-1111")]
    public void Wat_geen_code_kan_zijn_wordt_afgewezen_voor_er_gezocht_wordt(string? invoer)
    {
        Assert.Null(HuishoudLeden.Normaliseer(invoer));
    }

    [Fact]
    public void De_code_zelf_staat_niet_in_de_database()
    {
        var code = HuishoudLeden.NieuweCode();
        Assert.Equal(8, code.Length);
        Assert.NotEqual(code, HuishoudLeden.Hash(code));
        Assert.Equal(64, HuishoudLeden.Hash(code).Length);
    }

    [Fact]
    public async Task Een_partner_komt_met_een_code_in_dezelfde_woning_en_de_eigen_lege_woning_verdwijnt()
    {
        await using var db = Db();
        var eigenaar = await Gebruiker(db, "ik@example.com", Nu.AddDays(-30), "Ons huis");
        var partner = await Gebruiker(db, "zij@example.com", Nu.AddDays(-1), "Thuis van haar");
        var haarOudeWoning = partner.HouseholdId!.Value;

        var code = await Code(eigenaar);
        var antwoord = await Accepteer(partner, code);

        Assert.Equal(200, Status(antwoord));
        var auth = Waarde<AuthResponse>(antwoord);
        Assert.Equal(eigenaar.HouseholdId, auth.Household!.Id);
        Assert.False(string.IsNullOrEmpty(auth.Token));

        await using var na = Db();
        Assert.Equal(eigenaar.HouseholdId, (await na.Users.FirstAsync(u => u.Id == partner.Id)).HouseholdId);
        Assert.False(await na.Households.AnyAsync(h => h.Id == haarOudeWoning));
        Assert.Equal(1, (await na.Users.FirstAsync(u => u.Id == partner.Id)).TokenGeneration);
    }

    [Fact]
    public async Task Na_deelnemen_is_het_oude_token_meteen_ongeldig_en_het_nieuwe_meteen_geldig()
    {
        // De generatie staat dertig seconden in het geheugen. Op de live server bleef daardoor het oude token
        // werken en werd het nieuwe geweigerd (30-12-2026), tot de cache verliep.
        await using var db = Db();
        var eigenaar = await Gebruiker(db, "ik@example.com");
        var partner = await Gebruiker(db, "zij@example.com");
        var dienst = Intrekking();
        Assert.True(await dienst.IsGeldigAsync(partner.Id, 0));

        await using var a = Db();
        await HuishoudLedenEndpoints.AccepterenAsync(new UitnodigingAccepterenRequest(await Code(eigenaar)), Als(partner), a, _klok, _tokens, dienst, default);

        Assert.False(await dienst.IsGeldigAsync(partner.Id, 0));
        Assert.True(await dienst.IsGeldigAsync(partner.Id, 1));
    }

    [Fact]
    public async Task Een_code_werkt_maar_een_keer()
    {
        await using var db = Db();
        var eigenaar = await Gebruiker(db, "ik@example.com");
        var een = await Gebruiker(db, "een@example.com");
        var twee = await Gebruiker(db, "twee@example.com");

        var code = await Code(eigenaar);
        Assert.Equal(200, Status(await Accepteer(een, code)));
        Assert.Equal(400, Status(await Accepteer(twee, code)));
    }

    [Fact]
    public async Task Een_code_verloopt_na_een_week()
    {
        await using var db = Db();
        var eigenaar = await Gebruiker(db, "ik@example.com");
        var partner = await Gebruiker(db, "zij@example.com");

        var code = await Code(eigenaar);
        _klok.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));

        Assert.Equal(400, Status(await Accepteer(partner, code)));
    }

    [Fact]
    public async Task Een_nieuwe_code_vervangt_de_vorige()
    {
        await using var db = Db();
        var eigenaar = await Gebruiker(db, "ik@example.com");
        var partner = await Gebruiker(db, "zij@example.com");

        var oud = await Code(eigenaar);
        var nieuw = await Code(eigenaar);

        Assert.Equal(400, Status(await Accepteer(partner, oud)));
        Assert.Equal(200, Status(await Accepteer(partner, nieuw)));
    }

    [Fact]
    public async Task Een_verzonnen_code_geeft_dezelfde_melding_als_een_verlopen_code()
    {
        await using var db = Db();
        var partner = await Gebruiker(db, "zij@example.com");

        var antwoord = await Accepteer(partner, "AAAA-BBBB");

        Assert.Equal(400, Status(antwoord));
        Assert.Contains("werkt niet", ((ProblemHttpResult)antwoord).ProblemDetails.Title);
    }

    [Fact]
    public async Task Een_lid_kan_niet_uitnodigen_alleen_de_eigenaar()
    {
        await using var db = Db();
        var eigenaar = await Gebruiker(db, "ik@example.com", Nu.AddDays(-30));
        var partner = await Gebruiker(db, "zij@example.com", Nu.AddDays(-1));
        Assert.Equal(200, Status(await Accepteer(partner, await Code(eigenaar))));

        await using var na = Db();
        var poging = await HuishoudLedenEndpoints.UitnodigenAsync(
            Als(await na.Users.FirstAsync(u => u.Id == partner.Id)), na, _klok, default);

        Assert.Equal(403, Status(poging));
    }

    [Fact]
    public async Task De_eigenaar_is_wie_eerst_in_de_woning_zat_ook_als_het_account_van_de_ander_ouder_is()
    {
        await using var db = Db();
        var eigenaar = await Gebruiker(db, "ik@example.com", Nu.AddDays(-5));
        var ouderAccount = await Gebruiker(db, "zij@example.com", Nu.AddDays(-400));
        Assert.Equal(200, Status(await Accepteer(ouderAccount, await Code(eigenaar))));

        await using var na = Db();
        var lijst = Waarde<HuishoudenLedenDto>(await HuishoudLedenEndpoints.LedenAsync(Als(eigenaar), na, default));

        Assert.Equal(2, lijst.Leden.Count);
        Assert.Equal(eigenaar.Id, lijst.Leden[0].UserId);
        Assert.True(lijst.Leden[0].IsEigenaar);
        Assert.True(lijst.JijBentEigenaar);
        Assert.False(lijst.Leden[1].IsEigenaar);
    }

    [Fact]
    public async Task Wie_echte_apparaten_in_zijn_eigen_woning_heeft_komt_er_niet_zomaar_uit()
    {
        await using var db = Db();
        var eigenaar = await Gebruiker(db, "ik@example.com");
        var partner = await Gebruiker(db, "zij@example.com");
        db.Devices.Add(new Device
        {
            Id = Guid.NewGuid(), HouseholdId = partner.HouseholdId!.Value, Brand = DeviceBrand.Zaptec,
            Name = "Laadpaal", ExternalId = "z1", EncryptedCredentials = "x", CreatedAt = Nu,
        });
        await db.SaveChangesAsync();

        var antwoord = await Accepteer(partner, await Code(eigenaar));

        Assert.Equal(409, Status(antwoord));
        await using var na = Db();
        Assert.NotEqual(eigenaar.HouseholdId, (await na.Users.FirstAsync(u => u.Id == partner.Id)).HouseholdId);
    }

    [Fact]
    public async Task Een_proefwoning_blokkeert_het_deelnemen_niet()
    {
        await using var db = Db();
        var eigenaar = await Gebruiker(db, "ik@example.com");
        var partner = await Gebruiker(db, "zij@example.com");
        db.Devices.Add(new Device
        {
            Id = Guid.NewGuid(), HouseholdId = partner.HouseholdId!.Value, Brand = DeviceBrand.Demo,
            Name = "Demo omvormer", ExternalId = "d1", EncryptedCredentials = "x", CreatedAt = Nu,
        });
        await db.SaveChangesAsync();

        Assert.Equal(200, Status(await Accepteer(partner, await Code(eigenaar))));
    }

    [Fact]
    public async Task De_eigenaar_haalt_een_lid_weg_en_die_krijgt_een_eigen_lege_woning()
    {
        await using var db = Db();
        var eigenaar = await Gebruiker(db, "ik@example.com", Nu.AddDays(-30));
        var partner = await Gebruiker(db, "zij@example.com", Nu.AddDays(-1));
        Assert.Equal(200, Status(await Accepteer(partner, await Code(eigenaar))));

        await using var weg = Db();
        var r = await HuishoudLedenEndpoints.LidVerwijderenAsync(partner.Id, Als(eigenaar), weg, _klok, Intrekking(), default);

        Assert.Equal(204, Status(r));
        await using var na = Db();
        var hij = await na.Users.FirstAsync(u => u.Id == partner.Id);
        Assert.NotNull(hij.HouseholdId);
        Assert.NotEqual(eigenaar.HouseholdId, hij.HouseholdId);
        Assert.Equal("Thuis", (await na.Households.FirstAsync(h => h.Id == hij.HouseholdId)).Name);
        Assert.True(hij.TokenGeneration >= 2, "zijn oude sessies zijn ingetrokken");
        Assert.True(await na.Households.AnyAsync(h => h.Id == eigenaar.HouseholdId), "de woning zelf blijft");
    }

    [Fact]
    public async Task Een_lid_kan_niemand_weghalen_en_de_eigenaar_niet_zichzelf()
    {
        await using var db = Db();
        var eigenaar = await Gebruiker(db, "ik@example.com", Nu.AddDays(-30));
        var partner = await Gebruiker(db, "zij@example.com", Nu.AddDays(-1));
        Assert.Equal(200, Status(await Accepteer(partner, await Code(eigenaar))));

        await using var a = Db();
        var lidProbeert = await HuishoudLedenEndpoints.LidVerwijderenAsync(eigenaar.Id, Als(await Vers(partner)), a, _klok, Intrekking(), default);
        await using var b = Db();
        var zelf = await HuishoudLedenEndpoints.LidVerwijderenAsync(eigenaar.Id, Als(eigenaar), b, _klok, Intrekking(), default);

        Assert.Equal(403, Status(lidProbeert));
        Assert.Equal(400, Status(zelf));
    }

    [Fact]
    public async Task Een_lid_kan_vertrekken_de_eigenaar_niet()
    {
        await using var db = Db();
        var eigenaar = await Gebruiker(db, "ik@example.com", Nu.AddDays(-30));
        var partner = await Gebruiker(db, "zij@example.com", Nu.AddDays(-1));
        Assert.Equal(200, Status(await Accepteer(partner, await Code(eigenaar))));

        await using var a = Db();
        var eigenaarProbeert = await HuishoudLedenEndpoints.VerlatenAsync(Als(eigenaar), a, _klok, _tokens, Intrekking(), default);
        await using var b = Db();
        var lid = await HuishoudLedenEndpoints.VerlatenAsync(Als(await Vers(partner)), b, _klok, _tokens, Intrekking(), default);

        Assert.Equal(409, Status(eigenaarProbeert));
        Assert.Equal(200, Status(lid));
        Assert.NotEqual(eigenaar.HouseholdId, Waarde<AuthResponse>(lid).Household!.Id);
    }

    [Fact]
    public async Task Wie_alleen_in_zijn_woning_zit_kan_niet_vertrekken()
    {
        await using var db = Db();
        var alleen = await Gebruiker(db, "ik@example.com");

        await using var a = Db();
        var r = await HuishoudLedenEndpoints.VerlatenAsync(Als(alleen), a, _klok, _tokens, Intrekking(), default);

        Assert.Equal(409, Status(r));
    }

    [Fact]
    public async Task Account_verwijderen_door_een_lid_haalt_alleen_dat_lid_weg()
    {
        await using var db = Db();
        var eigenaar = await Gebruiker(db, "ik@example.com", Nu.AddDays(-30));
        var partner = await Gebruiker(db, "zij@example.com", Nu.AddDays(-1));
        Assert.Equal(200, Status(await Accepteer(partner, await Code(eigenaar))));

        await using var weg = Db();
        var r = await HouseholdEndpoints.VerwijderAsync(Als(await Vers(partner)), weg, NullLoggerFactory.Instance, default);

        Assert.Equal(204, Status(r));
        await using var na = Db();
        Assert.False(await na.Users.AnyAsync(u => u.Id == partner.Id));
        Assert.True(await na.Users.AnyAsync(u => u.Id == eigenaar.Id));
        Assert.True(await na.Households.AnyAsync(h => h.Id == eigenaar.HouseholdId));
    }

    [Fact]
    public async Task De_eigenaar_kan_zijn_woning_niet_verwijderen_zolang_er_anderen_in_zitten()
    {
        await using var db = Db();
        var eigenaar = await Gebruiker(db, "ik@example.com", Nu.AddDays(-30));
        var partner = await Gebruiker(db, "zij@example.com", Nu.AddDays(-1));
        Assert.Equal(200, Status(await Accepteer(partner, await Code(eigenaar))));

        await using var weg = Db();
        var r = await HouseholdEndpoints.VerwijderAsync(Als(eigenaar), weg, NullLoggerFactory.Instance, default);

        Assert.Equal(409, Status(r));
        await using var na = Db();
        Assert.True(await na.Users.AnyAsync(u => u.Id == partner.Id));
        Assert.True(await na.Households.AnyAsync(h => h.Id == eigenaar.HouseholdId));
    }

    [Fact]
    public async Task Een_alleenstaande_verwijdert_zijn_woning_zoals_altijd()
    {
        await using var db = Db();
        var alleen = await Gebruiker(db, "ik@example.com");

        await using var weg = Db();
        var r = await HouseholdEndpoints.VerwijderAsync(Als(alleen), weg, NullLoggerFactory.Instance, default);

        Assert.Equal(204, Status(r));
        await using var na = Db();
        Assert.False(await na.Users.AnyAsync(u => u.Id == alleen.Id));
        Assert.False(await na.Households.AnyAsync(h => h.Id == alleen.HouseholdId));
    }
}
