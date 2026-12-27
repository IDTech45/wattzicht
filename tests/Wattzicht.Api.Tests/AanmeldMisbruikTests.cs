using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Wattzicht.Api.Data;
using Wattzicht.Api.Services;
using Wattzicht.Shared;

namespace Wattzicht.Api.Tests;

/// <summary>
/// Aanmelden en herstellen mochten door bots en mailbommen worden misbruikt: geen begrenzing per
/// ontvanger, IPv6-bezoekers die elk verzoek een ander adres uit hun blok namen, en een account dat
/// door een demo-woning voor altijd bleef staan.
/// </summary>
public sealed class AanmeldMisbruikTests
{
    private static readonly DateTimeOffset Nu = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Een_adres_krijgt_hoogstens_drie_mails_per_uur()
    {
        var klok = new FakeTimeProvider(Nu);
        var limiet = new OntvangerLimiet(klok);

        Assert.True(limiet.Mag("slachtoffer@example.com"));
        Assert.True(limiet.Mag("slachtoffer@example.com"));
        Assert.True(limiet.Mag("slachtoffer@example.com"));
        Assert.False(limiet.Mag("slachtoffer@example.com"));
        Assert.False(limiet.Mag("SLACHTOFFER@example.com"));   // hoofdletters helpen niet

        Assert.True(limiet.Mag("een-ander@example.com"));       // een ander adres heeft er geen last van
    }

    [Fact]
    public void Na_een_uur_mag_het_weer()
    {
        var klok = new FakeTimeProvider(Nu);
        var limiet = new OntvangerLimiet(klok);
        for (var i = 0; i < OntvangerLimiet.MaximumPerUur; i++) limiet.Mag("a@example.com");
        Assert.False(limiet.Mag("a@example.com"));

        klok.Advance(OntvangerLimiet.Venster + TimeSpan.FromSeconds(1));

        Assert.True(limiet.Mag("a@example.com"));
    }

    [Fact]
    public void Een_leeg_adres_krijgt_nooit_mail()
    {
        var limiet = new OntvangerLimiet(new FakeTimeProvider(Nu));

        Assert.False(limiet.Mag(null));
        Assert.False(limiet.Mag("  "));
    }

    [Fact]
    public void Ipv6_wordt_per_blok_van_64_geteld_ipv4_per_adres()
    {
        var een = ClientSleutel.Van(IPAddress.Parse("2001:db8:1234:5678:1::1"));
        var twee = ClientSleutel.Van(IPAddress.Parse("2001:db8:1234:5678:ffff:ffff:ffff:ffff"));
        var ander = ClientSleutel.Van(IPAddress.Parse("2001:db8:1234:5679::1"));

        Assert.Equal(een, twee);
        Assert.NotEqual(een, ander);
        Assert.Equal("203.0.113.9", ClientSleutel.Van(IPAddress.Parse("203.0.113.9")));
        Assert.Equal("203.0.113.9", ClientSleutel.Van(IPAddress.Parse("::ffff:203.0.113.9")));
        Assert.Equal("onbekend", ClientSleutel.Van(null));
    }

    [Fact]
    public void In_productie_staat_de_sleutel_uit_een_mail_niet_in_het_logboek()
    {
        var tekst = "Klik: https://wattzicht.nl/herstel?token=GEHEIM123abc&x=1 en https://api/auth/verify?token=ANDERS-456";

        var gemaskeerd = SmtpMailVerzender.SleutelsMaskeren(tekst);

        Assert.DoesNotContain("GEHEIM123abc", gemaskeerd);
        Assert.DoesNotContain("ANDERS-456", gemaskeerd);
        Assert.Contains("token=***", gemaskeerd);
        Assert.Contains("x=1", gemaskeerd);
    }

    [Fact]
    public async Task Een_onbevestigd_account_met_alleen_de_proefwoning_wordt_wel_opgeruimd()
    {
        var naam = Guid.NewGuid().ToString();
        var installateur = Guid.NewGuid();
        var woning = Guid.NewGuid();
        var oud = Nu - Emailbevestiging.BewaartermijnOnbevestigd - TimeSpan.FromDays(1);

        await using (var db = Db(naam))
        {
            db.Installers.Add(new Installer
            {
                Id = installateur, Name = "T", Slug = "t", ApprovedAt = Nu, CreatedAt = Nu,
            });
            db.Households.Add(new Household { Id = woning, Name = "Thuis", InstallerId = installateur, CreatedAt = oud });
            db.Users.Add(new User
            {
                Id = Guid.NewGuid(), Email = "bot@example.com", PasswordHash = "x", Role = UserRole.Resident,
                HouseholdId = woning, InstallerId = installateur, CreatedAt = oud,
            });
            db.Devices.Add(new Device
            {
                Id = Guid.NewGuid(), HouseholdId = woning, Brand = DeviceBrand.Demo, Type = DeviceType.Inverter,
                Name = "Demo", ExternalId = "demo-1", EncryptedCredentials = "", CreatedAt = oud,
            });
            await db.SaveChangesAsync();
        }

        await using (var db = Db(naam))
        {
            var weg = await OnbevestigdOpruimen.UitvoerenAsync(db, Nu);
            Assert.Equal(1, weg);
        }
    }

    [Fact]
    public async Task Een_onbevestigd_account_met_een_echt_apparaat_blijft_staan()
    {
        var naam = Guid.NewGuid().ToString();
        var installateur = Guid.NewGuid();
        var woning = Guid.NewGuid();
        var oud = Nu - Emailbevestiging.BewaartermijnOnbevestigd - TimeSpan.FromDays(1);

        await using (var db = Db(naam))
        {
            db.Installers.Add(new Installer
            {
                Id = installateur, Name = "T", Slug = "t", ApprovedAt = Nu, CreatedAt = Nu,
            });
            db.Households.Add(new Household { Id = woning, Name = "Thuis", InstallerId = installateur, CreatedAt = oud });
            db.Users.Add(new User
            {
                Id = Guid.NewGuid(), Email = "echt@example.com", PasswordHash = "x", Role = UserRole.Resident,
                HouseholdId = woning, InstallerId = installateur, CreatedAt = oud,
            });
            db.Devices.Add(new Device
            {
                Id = Guid.NewGuid(), HouseholdId = woning, Brand = DeviceBrand.Zaptec, Type = DeviceType.Charger,
                Name = "Paal", ExternalId = "z1", EncryptedCredentials = "", CreatedAt = oud,
            });
            await db.SaveChangesAsync();
        }

        await using (var db = Db(naam))
        {
            Assert.Equal(0, await OnbevestigdOpruimen.UitvoerenAsync(db, Nu));
        }
    }

    private static AppDbContext Db(string naam) => new(
        new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(naam).Options, TenantContext.System);
}
