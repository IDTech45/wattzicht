using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Wattzicht.Api.Data;
using Wattzicht.Api.Endpoints;
using Wattzicht.Api.Services;
using Wattzicht.Shared;

namespace Wattzicht.Api.Tests;

/// <summary>
/// Het klantvenster in het beheerscherm.
///
/// Dit endpoint kijkt met opzet dwars door de tenantscheiding heen: de beheerder moet een klant van
/// elke installateur kunnen openen, ook een klant die zijn installateur geen toestemming gaf om mee
/// te kijken. Die toestemming gaat over de installateur, niet over ons.
///
/// Daarnaast legt dit vast wat er in het venster hoort te staan. De tabel liet alleen zien dát er
/// iets haperde; voor support is de vraag wie het is, hoe je hem bereikt en welk apparaat welke
/// fout geeft. Verdwijnt een van die drie uit de DTO, dan valt deze test om.
/// </summary>
public sealed class BeheerKlantvensterTests
{
    private readonly string _dbName = Guid.NewGuid().ToString();
    private static readonly Guid Installateur = Guid.NewGuid();
    private static readonly Guid AndereInstallateur = Guid.NewGuid();
    private static readonly Guid Huis = Guid.NewGuid();
    private static readonly Guid Apparaat = Guid.NewGuid();
    private static readonly DateTimeOffset Nu = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    /// <summary>De beheerder zoals hij echt binnenkomt: rol Admin, hangend aan één installateur.</summary>
    private static TenantContext AlsBeheerder(Guid hangtAan)
    {
        var claims = new List<Claim>
        {
            new(WattzichtClaims.UserId, Guid.NewGuid().ToString()),
            new(WattzichtClaims.Role, nameof(UserRole.Admin)),
            new(WattzichtClaims.InstallerId, hangtAan.ToString()),
        };
        var identity = new ClaimsIdentity(claims, "test", WattzichtClaims.Email, WattzichtClaims.Role);
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
        return new TenantContext(new HttpContextAccessor { HttpContext = http });
    }

    private AppDbContext Create(TenantContext tenant) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_dbName).Options, tenant);

    public BeheerKlantvensterTests()
    {
        using var db = Create(TenantContext.System);
        db.Installers.AddRange(
            new Installer
            {
                Id = Installateur, Name = "Triple Energie", Slug = "triple", CreatedAt = Nu,
                ContactEmail = "info@triple-energie.nl", Phone = "0612345678"
            },
            new Installer { Id = AndereInstallateur, Name = "Ander bedrijf", Slug = "ander", CreatedAt = Nu });

        db.Households.Add(new Household
        {
            Id = Huis, Name = "Familie Jansen", City = "Enschede", PostalCode = "7511",
            InstallerId = Installateur, InstallerAccessGranted = false, CreatedAt = Nu.AddDays(-10),
        });

        db.Users.Add(new User
        {
            Id = Guid.NewGuid(), Email = "jansen@example.nl", PasswordHash = "x", Role = UserRole.Resident,
            HouseholdId = Huis, InstallerId = Installateur, CreatedAt = Nu.AddDays(-10),
        });

        db.Devices.Add(new Device
        {
            Id = Apparaat, HouseholdId = Huis, Type = DeviceType.Inverter, Brand = DeviceBrand.Solax,
            Name = "Omvormer achter", ExternalId = "SX-123", EncryptedCredentials = "x",
            LastSeenAt = Nu.AddHours(-30), LastError = "401 van de leverancier", CreatedAt = Nu.AddDays(-10),
        });

        db.Alerts.Add(new Alert
        {
            Id = Guid.NewGuid(), DeviceId = Apparaat, Type = AlertType.Offline,
            Message = "Levert al een etmaal niets", Since = Nu.AddHours(-26),
        });

        db.Readings.Add(new Reading { DeviceId = Apparaat, Timestamp = Nu.AddHours(-2), PvPowerW = 1200 });
        db.Readings.Add(new Reading { DeviceId = Apparaat, Timestamp = Nu.AddDays(-3), PvPowerW = 900 });

        db.SaveChanges();
    }

    private async Task<AdminHouseholdDetailDto> OpenAsync(Guid id, TenantContext tenant)
    {
        await using var db = Create(tenant);
        var klok = new FakeTimeProvider(Nu);
        var result = await AdminEndpoints.HouseholdDetailAsync(id, db, klok, CancellationToken.None);
        var ok = Assert.IsType<Ok<AdminHouseholdDetailDto>>(result);
        Assert.NotNull(ok.Value);
        return ok.Value;
    }

    [Fact]
    public async Task Een_klant_van_een_andere_installateur_gaat_gewoon_open()
    {
        // Een beheerder hangt administratief aan één installateur. Zou dit endpoint de gewone
        // queryfilters volgen, dan kreeg hij bij elke andere klant een 404.
        var detail = await OpenAsync(Huis, AlsBeheerder(AndereInstallateur));

        Assert.Equal("Familie Jansen", detail.Name);
        Assert.Equal("Triple Energie", detail.InstallerName);
    }

    [Fact]
    public async Task Zonder_toestemming_om_mee_te_kijken_zien_wij_de_klant_nog_steeds()
    {
        var detail = await OpenAsync(Huis, TenantContext.System);

        Assert.False(detail.InstallerAccessGranted);
        Assert.Equal("Familie Jansen", detail.Name);
    }

    [Fact]
    public async Task Het_venster_toont_contact_apparaat_en_storing()
    {
        var detail = await OpenAsync(Huis, TenantContext.System);

        // Hoe bereik ik hem.
        Assert.Equal("jansen@example.nl", Assert.Single(detail.Bewoners).Email);
        Assert.Equal("info@triple-energie.nl", detail.InstallerEmail);

        // Wat hangt er.
        var apparaat = Assert.Single(detail.Apparaten);
        Assert.Equal("Solax", apparaat.Merk);
        Assert.Equal("SX-123", apparaat.ExternalId);

        // En wat gaat er mis.
        Assert.Equal("401 van de leverancier", apparaat.LastError);
        Assert.Equal("Levert al een etmaal niets", Assert.Single(detail.Meldingen).Bericht);

        // Eén meting in het laatste etmaal, die van drie dagen terug telt niet mee.
        Assert.Equal(1, detail.MetingenLaatste24Uur);
    }

    [Fact]
    public async Task Een_onbekende_klant_geeft_niet_gevonden()
    {
        await using var db = Create(TenantContext.System);
        var result = await AdminEndpoints.HouseholdDetailAsync(
            Guid.NewGuid(), db, new FakeTimeProvider(Nu), CancellationToken.None);

        Assert.IsType<NotFound>(result);
    }
}
