using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wattzicht.Api.Data;
using Wattzicht.Api.Services;
using Wattzicht.Shared;

namespace Wattzicht.Api.Tests;

/// <summary>
/// Wat zet de seeder klaar op een echte omgeving, en wat juist niet.
///
/// Twee dingen liepen hier mis. Het eerste: de wachtwoorden van het beheer-, installateurs- en
/// demo-account hadden een vaste terugvaloptie die in de broncode te lezen staat, en compose geeft
/// die variabelen leeg door zodra je ze vergeet te vullen. Op de productieserver stond daarmee een
/// beheerder klaar met een bekend wachtwoord. Het tweede: de demo-woning met een gesimuleerde
/// dagcurve werd overal aangemaakt, dus ook in het portal van een installateur die daar zijn echte
/// klanten verwacht.
/// </summary>
public sealed class DbSeederTests
{
    [Fact]
    public async Task Zonder_wachtwoorden_komt_er_buiten_Development_geen_enkel_account()
    {
        await using var services = Bouw("Production", new Dictionary<string, string?>());

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // De installateur zelf mag er wel staan: dat is geen inlog, alleen een rij met naam en logo.
        Assert.True(await db.Installers.IgnoreQueryFilters().AnyAsync(i => i.Id == DbSeeder.VoorbeeldInstallateurId));
        Assert.Empty(await db.Users.IgnoreQueryFilters().ToListAsync());
    }

    [Fact]
    public async Task Met_ingestelde_wachtwoorden_komen_beheerder_en_installateur_er_wel()
    {
        await using var services = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:AdminPassword"] = "een-echt-ingesteld-wachtwoord",
            ["Seed:InstallerPassword"] = "ook-echt-ingesteld",
        });

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = await db.Users.IgnoreQueryFilters().ToListAsync();

        Assert.Contains(users, u => u.Email == DbSeeder.AdminEmail && u.Role == UserRole.Admin);
        Assert.Contains(users, u => u.Email == DbSeeder.InstallerEmail && u.Role == UserRole.Installer);
        Assert.DoesNotContain(users, u => u.Email == DbSeeder.DemoEmail);
    }

    [Fact]
    public async Task Een_lege_omgevingsvariabele_telt_als_niet_ingesteld()
    {
        // Precies wat compose doet met ${SEED_ADMIN_PASSWORD:-} als je hem vergeet te vullen.
        await using var services = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:AdminPassword"] = "",
            ["Seed:InstallerPassword"] = "   ",
        });

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Empty(await db.Users.IgnoreQueryFilters().ToListAsync());
    }

    [Fact]
    public async Task De_demo_woning_blijft_weg_tenzij_je_hem_expliciet_aanzet()
    {
        await using var services = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:AdminPassword"] = "ingesteld",
            ["Seed:InstallerPassword"] = "ingesteld",
            ["Seed:DemoPassword"] = "ingesteld",
        });

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.Empty(await db.Households.IgnoreQueryFilters().ToListAsync());
        Assert.Empty(await db.Devices.IgnoreQueryFilters().ToListAsync());
    }

    [Fact]
    public async Task Met_Seed_Demo_aan_komt_de_demo_woning_er_met_drie_apparaten()
    {
        await using var services = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:AdminPassword"] = "ingesteld",
            ["Seed:InstallerPassword"] = "ingesteld",
            ["Seed:Demo"] = "true",
            ["Seed:DemoPassword"] = "ingesteld",
        });

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var devices = await db.Devices.IgnoreQueryFilters().ToListAsync();

        Assert.Single(await db.Households.IgnoreQueryFilters().ToListAsync());
        Assert.Equal(3, devices.Count);
        Assert.All(devices, d => Assert.Equal(DeviceBrand.Demo, d.Brand));
    }

    [Fact]
    public async Task In_Development_mag_de_vaste_terugvaloptie_nog_wel()
    {
        await using var services = Bouw("Development", new Dictionary<string, string?>());

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = await db.Users.IgnoreQueryFilters().ToListAsync();

        Assert.Contains(users, u => u.Email == DbSeeder.AdminEmail);
        Assert.Contains(users, u => u.Email == DbSeeder.DemoEmail);
    }

    [Fact]
    public async Task Twee_keer_seeden_verandert_niets_meer()
    {
        await using var services = Bouw("Development", new Dictionary<string, string?>());

        await DbSeeder.SeedAsync(services);
        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.Single(await db.Installers.IgnoreQueryFilters().ToListAsync());
        Assert.Single(await db.Households.IgnoreQueryFilters().ToListAsync());
        Assert.Equal(3, await db.Devices.IgnoreQueryFilters().CountAsync());
        Assert.Equal(3, await db.Users.IgnoreQueryFilters().CountAsync());
    }

    [Fact]
    public async Task Een_al_bestaand_beheeraccount_krijgt_het_ingestelde_wachtwoord()
    {
        // De situatie op de server: de oude seeder maakte de beheerder al aan met het wachtwoord uit
        // de broncode. Alleen de nieuwe regel hierboven haalt dat account niet weg.
        var dbName = Guid.NewGuid().ToString();
        await using (var oud = Bouw("Development", new Dictionary<string, string?>(), dbName))
        {
            await DbSeeder.SeedAsync(oud);
        }

        await using var services = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:AdminPassword"] = "nu-een-echt-geheim",
        }, dbName);

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
        var admin = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == DbSeeder.AdminEmail);

        Assert.True(hasher.Verify("nu-een-echt-geheim", admin.PasswordHash));
        Assert.False(hasher.Verify("Admin123!", admin.PasswordHash));
    }

    [Fact]
    public async Task Het_adres_van_de_beheerder_mag_je_zelf_kiezen()
    {
        await using var services = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:AdminAccount"] = "Ibo@Wattzicht.NL",
            ["Seed:AdminPassword"] = "een-eigen-wachtwoord",
        });

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = await db.Users.IgnoreQueryFilters().ToListAsync();

        // Adressen worden kleingeschreven bewaard, net als bij inloggen en registreren.
        Assert.Contains(users, u => u.Email == "ibo@wattzicht.nl" && u.Role == UserRole.Admin);
        Assert.DoesNotContain(users, u => u.Email == DbSeeder.AdminEmail);
    }

    [Fact]
    public async Task Een_wachtwoord_uit_onze_eigen_broncode_wordt_geweigerd()
    {
        // Admin123! als instelling invullen voelt als iets dichtzetten, maar dat wachtwoord staat in de
        // git-geschiedenis van deze repo. Dan is het geen wachtwoord meer.
        await using var services = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:AdminPassword"] = "Admin123!",
            ["Seed:InstallerPassword"] = "Installateur123!",
        });

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Empty(await db.Users.IgnoreQueryFilters().ToListAsync());
    }

    [Fact]
    public async Task Een_geweigerd_wachtwoord_overschrijft_ook_geen_bestaand_account()
    {
        var dbName = Guid.NewGuid().ToString();
        await using (var eerst = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:AdminPassword"] = "het-goede-wachtwoord",
        }, dbName))
        {
            await DbSeeder.SeedAsync(eerst);
        }

        await using var services = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:AdminPassword"] = "Admin123!",
        }, dbName);

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
        var admin = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == DbSeeder.AdminEmail);

        Assert.True(hasher.Verify("het-goede-wachtwoord", admin.PasswordHash));
        Assert.False(hasher.Verify("Admin123!", admin.PasswordHash));
    }

    [Fact]
    public async Task Een_al_bestaande_demo_woning_krijgt_het_ingestelde_wachtwoord()
    {
        // Zo liep het mis op de server: de demo-woning was er al, en daarna wees Seed:DemoPassword
        // naar een wachtwoord dat nergens meer op inlogde. De reviewer van Google Play kreeg dus een
        // wachtwoord dat het niet deed.
        var dbName = Guid.NewGuid().ToString();
        await using (var eerst = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:Demo"] = "true",
            ["Seed:AdminPassword"] = "beheerder-geheim",
            ["Seed:InstallerPassword"] = "installateur-geheim",
            ["Seed:DemoPassword"] = "het-oude-demo-wachtwoord",
        }, dbName))
        {
            await DbSeeder.SeedAsync(eerst);
        }

        await using var services = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:Demo"] = "true",
            ["Seed:AdminPassword"] = "beheerder-geheim",
            ["Seed:InstallerPassword"] = "installateur-geheim",
            ["Seed:DemoPassword"] = "het-nieuwe-demo-wachtwoord",
        }, dbName);

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
        var demo = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == DbSeeder.DemoEmail);

        Assert.True(hasher.Verify("het-nieuwe-demo-wachtwoord", demo.PasswordHash));
        Assert.False(hasher.Verify("het-oude-demo-wachtwoord", demo.PasswordHash));
    }

    [Fact]
    public async Task Een_demo_account_volgt_de_instelling_ook_als_Seed_Demo_uit_staat()
    {
        // De stand op productie: de demo-woning is ooit met Seed:Demo aan aangemaakt en staat er nog,
        // maar de instelling staat inmiddels uit. Het wachtwoord moet dan nog steeds de instelling
        // volgen, want dat is wat de reviewer van Google Play invult.
        var dbName = Guid.NewGuid().ToString();
        await using (var eerst = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:Demo"] = "true",
            ["Seed:AdminPassword"] = "beheerder-geheim",
            ["Seed:InstallerPassword"] = "installateur-geheim",
            ["Seed:DemoPassword"] = "het-oude-demo-wachtwoord",
        }, dbName))
        {
            await DbSeeder.SeedAsync(eerst);
        }

        await using var services = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:Demo"] = "false",
            ["Seed:AdminPassword"] = "beheerder-geheim",
            ["Seed:InstallerPassword"] = "installateur-geheim",
            ["Seed:DemoPassword"] = "het-nieuwe-demo-wachtwoord",
        }, dbName);

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
        var demo = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == DbSeeder.DemoEmail);

        Assert.True(hasher.Verify("het-nieuwe-demo-wachtwoord", demo.PasswordHash));
    }

    [Fact]
    public async Task Een_al_bestaand_installateursaccount_krijgt_het_ingestelde_wachtwoord()
    {
        var dbName = Guid.NewGuid().ToString();
        await using (var eerst = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:AdminPassword"] = "beheerder-geheim",
            ["Seed:InstallerPassword"] = "het-oude-wachtwoord",
        }, dbName))
        {
            await DbSeeder.SeedAsync(eerst);
        }

        await using var services = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:AdminPassword"] = "beheerder-geheim",
            ["Seed:InstallerPassword"] = "het-nieuwe-wachtwoord",
        }, dbName);

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
        var installateur = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == DbSeeder.InstallerEmail);

        Assert.True(hasher.Verify("het-nieuwe-wachtwoord", installateur.PasswordHash));
    }

    /// <summary>
    /// De voorbeeldinstallateur heette tot 01-12-2026 "Triple Energie": een bestaand bedrijf, met
    /// hun logo van hun eigen site en een adres op hun eigen domein, terwijl er niets getekend was.
    /// Op de servers die al draaien staat die rij er nog, en die moet bij de eerste start opgeruimd
    /// worden. De sleutel blijft dezelfde, anders raakt de demo-woning eronder los.
    /// </summary>
    [Fact]
    public async Task Een_oude_rij_met_een_echte_bedrijfsnaam_wordt_hernoemd()
    {
        var dbNaam = Guid.NewGuid().ToString();
        await using (var eerder = Bouw("Production", new Dictionary<string, string?>(), dbNaam))
        {
            var db = eerder.GetRequiredService<AppDbContext>();
            db.Installers.Add(new Installer
            {
                Id = DbSeeder.VoorbeeldInstallateurId,
                Name = "Triple Energie",
                Slug = "triple-energie",
                LogoUrl = "https://www.triple-energie.nl/logo.png",
                QuoteUrl = "https://www.triple-energie.nl/offerte",
                ContactEmail = "info@triple-energie.nl",
                City = "Enschede",
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        await using var services = Bouw("Production", new Dictionary<string, string?>(), dbNaam);
        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var na = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Installers
            .IgnoreQueryFilters()
            .SingleAsync(i => i.Id == DbSeeder.VoorbeeldInstallateurId);

        Assert.Equal(DbSeeder.VoorbeeldInstallateurNaam, na.Name);
        Assert.Equal(DbSeeder.VoorbeeldInstallateurSlug, na.Slug);

        // Logo, offertelink en adres wijzen allemaal naar hun domein. Blijft daar iets van staan,
        // dan staat hun merk nog steeds in de app van een bewoner.
        Assert.Null(na.LogoUrl);
        Assert.Null(na.QuoteUrl);
        Assert.Null(na.ContactEmail);
    }

    /// <summary>
    /// En het account om mee te oefenen hoort op ons eigen domein te staan, niet op dat van een
    /// bedrijf dat er niets mee te maken heeft.
    /// </summary>
    [Fact]
    public void Het_installateursaccount_staat_op_ons_eigen_domein()
    {
        Assert.EndsWith("@wattzicht.nl", DbSeeder.InstallerEmail);
    }

    /// <summary>
    /// Het oefenaccount stond op het domein van een echt bedrijf. Dat moet weg, maar alleen als de
    /// vervanger op ons eigen domein er al staat: anders is er ineens geen installateursaccount
    /// meer om mee te oefenen.
    /// </summary>
    [Fact]
    public async Task Het_oude_account_op_een_vreemd_domein_gaat_weg()
    {
        var dbNaam = Guid.NewGuid().ToString();
        await using (var eerder = Bouw("Production", new Dictionary<string, string?>(), dbNaam))
        {
            var db = eerder.GetRequiredService<AppDbContext>();
            db.Installers.Add(new Installer
            {
                Id = DbSeeder.VoorbeeldInstallateurId,
                Name = "Triple Energie",
                Slug = "triple-energie",
                CreatedAt = DateTimeOffset.UtcNow,
            });
            db.Users.Add(new User
            {
                Id = Guid.NewGuid(),
                Email = "installateur@triple-energie.nl",
                Role = UserRole.Installer,
                InstallerId = DbSeeder.VoorbeeldInstallateurId,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            db.Users.Add(new User
            {
                Id = Guid.NewGuid(),
                Email = DbSeeder.InstallerEmail,
                Role = UserRole.Installer,
                InstallerId = DbSeeder.VoorbeeldInstallateurId,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        await using var services = Bouw("Production", new Dictionary<string, string?>(), dbNaam);
        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var users = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users
            .IgnoreQueryFilters().Select(u => u.Email).ToListAsync();

        Assert.DoesNotContain("installateur@triple-energie.nl", users);
        Assert.Contains(DbSeeder.InstallerEmail, users);
    }

    /// <summary>
    /// En zonder vervanger blijft hij staan. Een opruiming die het laatste installateursaccount
    /// weggooit is erger dan het adres dat er even blijft staan.
    /// </summary>
    [Fact]
    public async Task Zonder_vervanger_blijft_het_oude_account_staan()
    {
        var dbNaam = Guid.NewGuid().ToString();
        await using (var eerder = Bouw("Production", new Dictionary<string, string?>(), dbNaam))
        {
            var db = eerder.GetRequiredService<AppDbContext>();
            db.Installers.Add(new Installer
            {
                Id = DbSeeder.VoorbeeldInstallateurId,
                Name = "Triple Energie",
                Slug = "triple-energie",
                CreatedAt = DateTimeOffset.UtcNow,
            });
            db.Users.Add(new User
            {
                Id = Guid.NewGuid(),
                Email = "installateur@triple-energie.nl",
                Role = UserRole.Installer,
                InstallerId = DbSeeder.VoorbeeldInstallateurId,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        // Geen Seed:InstallerPassword, dus de seeder maakt de vervanger niet aan.
        await using var services = Bouw("Production", new Dictionary<string, string?>(), dbNaam);
        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var users = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users
            .IgnoreQueryFilters().Select(u => u.Email).ToListAsync();

        Assert.Contains("installateur@triple-energie.nl", users);
    }

    private static ServiceProvider Bouw(string environment, Dictionary<string, string?> settings, string? dbName = null)
    {
        dbName ??= Guid.NewGuid().ToString();
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        services.AddSingleton<IHostEnvironment>(new Microsoft.Extensions.Hosting.Internal.HostingEnvironment { EnvironmentName = environment });
        services.AddSingleton<PasswordHasher>();
        services.AddSingleton<CredentialProtector>();
        services.AddSingleton(TenantContext.System);
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(dbName));

        return services.BuildServiceProvider();
    }
}
