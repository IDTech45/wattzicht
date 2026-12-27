using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Wattzicht.Api.Data;
using Wattzicht.Api.Services;
using Wattzicht.Shared;

namespace Wattzicht.Api.Tests;

/// <summary>
/// Een token dat ooit is uitgegeven bleef zeven dagen geldig en werd bij elke app-start vernieuwd, ook
/// nadat de eigenaar zijn wachtwoord had gewijzigd of het account door een ander was klaargezet. Het
/// token draagt nu de generatie van de gebruiker; wie die ophoogt zet alle oude tokens buiten.
/// </summary>
public sealed class SessieIntrekkingTests
{
    private static readonly DateTimeOffset Nu = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Installateur = Guid.NewGuid();

    private readonly string _dbNaam = Guid.NewGuid().ToString();
    private readonly ServiceProvider _diensten;

    public SessieIntrekkingTests()
    {
        var services = new ServiceCollection();
        services.AddMemoryCache();
        services.AddScoped(_ => new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_dbNaam).Options, TenantContext.System));
        _diensten = services.BuildServiceProvider();

        using var db = Db();
        db.Installers.Add(new Installer
        {
            Id = Installateur, Name = "Triple Energie", Slug = "triple-energie", ApprovedAt = Nu, CreatedAt = Nu,
        });
        db.SaveChanges();
    }

    private AppDbContext Db() => new(
        new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_dbNaam).Options, TenantContext.System);

    private User NieuweGebruiker()
    {
        using var db = Db();
        var gebruiker = new User
        {
            Id = Guid.NewGuid(), Email = $"{Guid.NewGuid():N}@example.com", PasswordHash = "x",
            Role = UserRole.Resident, InstallerId = Installateur, CreatedAt = Nu,
        };
        db.Users.Add(gebruiker);
        db.SaveChanges();
        return gebruiker;
    }

    private SessieIntrekking Dienst() => new(
        _diensten.GetRequiredService<IServiceScopeFactory>(), _diensten.GetRequiredService<IMemoryCache>());

    [Fact]
    public async Task Een_token_met_de_huidige_generatie_is_geldig()
    {
        var gebruiker = NieuweGebruiker();

        Assert.True(await Dienst().IsGeldigAsync(gebruiker.Id, 0));
    }

    [Fact]
    public async Task Na_ophogen_is_het_oude_token_ongeldig_en_het_nieuwe_geldig()
    {
        var gebruiker = NieuweGebruiker();
        var dienst = Dienst();
        Assert.True(await dienst.IsGeldigAsync(gebruiker.Id, 0));

        await using (var db = Db())
        {
            var rij = await db.Users.FirstAsync(u => u.Id == gebruiker.Id);
            rij.TokenGeneration++;
            await db.SaveChangesAsync();
        }

        dienst.Vergeten(gebruiker.Id);

        Assert.False(await dienst.IsGeldigAsync(gebruiker.Id, 0));
        Assert.True(await dienst.IsGeldigAsync(gebruiker.Id, 1));
    }

    [Fact]
    public async Task Een_verwijderde_of_onbekende_gebruiker_heeft_geen_geldig_token()
    {
        Assert.False(await Dienst().IsGeldigAsync(Guid.NewGuid(), 0));
        Assert.False(await Dienst().IsGeldigAsync(Guid.Empty, 0));
    }

    [Fact]
    public void Een_token_bevat_de_generatie_en_een_token_van_voor_de_invoering_telt_als_nul()
    {
        var opties = new JwtOptions { Secret = new string('x', 40) };
        var tokens = new TokenService(opties, TimeProvider.System);
        var gebruiker = new User
        {
            Id = Guid.NewGuid(), Email = "a@example.com", Role = UserRole.Resident,
            InstallerId = Installateur, TokenGeneration = 3,
        };

        var (token, _) = tokens.CreateToken(gebruiker);
        var handler = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler { MapInboundClaims = false };
        var principal = handler.ValidateToken(token, tokens.ValidationParameters, out _);

        Assert.Equal(3, principal.GetGeneratie());
        Assert.Equal(0, new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity()).GetGeneratie());
    }

    [Fact]
    public void Een_wachtwoordherstel_en_het_opeisen_van_een_account_hogen_de_generatie_op()
    {
        var onbevestigd = new User { PasswordHash = "van-een-ander", TokenGeneration = 0 };

        Assert.True(OnbevestigdAccount.Opeisen(onbevestigd, Nu));

        Assert.Equal(string.Empty, onbevestigd.PasswordHash);
        Assert.Equal(1, onbevestigd.TokenGeneration);
        Assert.Equal(Nu, onbevestigd.EmailVerifiedAt);
    }

    [Fact]
    public void Een_bevestigd_account_wordt_niet_aangeraakt()
    {
        var bevestigd = new User { PasswordHash = "eigen", TokenGeneration = 2, EmailVerifiedAt = Nu.AddDays(-3) };

        Assert.False(OnbevestigdAccount.Opeisen(bevestigd, Nu));

        Assert.Equal("eigen", bevestigd.PasswordHash);
        Assert.Equal(2, bevestigd.TokenGeneration);
    }

    [Fact]
    public void Het_opeisen_wist_ook_de_sleutels_uit_openstaande_mails()
    {
        var onbevestigd = new User
        {
            PasswordHash = "x", VerifyTokenHash = "a", VerifyTokenExpiresAt = Nu.AddDays(1),
            ResetTokenHash = "b", ResetTokenExpiresAt = Nu.AddHours(1),
        };

        OnbevestigdAccount.Opeisen(onbevestigd, Nu);

        Assert.Null(onbevestigd.VerifyTokenHash);
        Assert.Null(onbevestigd.ResetTokenHash);
    }
}
