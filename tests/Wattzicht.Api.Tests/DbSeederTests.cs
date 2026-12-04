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
        Assert.True(await db.Installers.IgnoreQueryFilters().AnyAsync(i => i.Id == DbSeeder.TripleEnergieId));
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

        // In Development geldt de terugvaloptie voor alle wachtwoorden, dus hier staan twee woningen:
        // de demo-woning en de beoordelingswoning voor de appwinkels, elk met drie apparaten. Het gaat
        // er hier om dat een tweede ronde niets verdubbelt.
        Assert.Single(await db.Installers.IgnoreQueryFilters().ToListAsync());
        Assert.Equal(2, await db.Households.IgnoreQueryFilters().CountAsync());
        Assert.Equal(6, await db.Devices.IgnoreQueryFilters().CountAsync());
        Assert.Equal(4, await db.Users.IgnoreQueryFilters().CountAsync());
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
    /// Op 01-12-2026 is de eerste testinstallateur een paar uur lang hernoemd naar een anonieme
    /// voorbeeldrij, op een verkeerde aanname. Triple Energie hoort er gewoon te staan. Servers die
    /// in dat venster draaiden moeten bij de eerste start weer goed komen.
    /// </summary>
    [Fact]
    public async Task Een_rij_die_hernoemd_was_komt_weer_goed()
    {
        var dbNaam = Guid.NewGuid().ToString();
        await using (var eerder = Bouw("Production", new Dictionary<string, string?>(), dbNaam))
        {
            var db = eerder.GetRequiredService<AppDbContext>();
            db.Installers.Add(new Installer
            {
                Id = DbSeeder.TripleEnergieId,
                Name = "Voorbeeld Installatietechniek",
                Slug = "voorbeeld",
                CreatedAt = DateTimeOffset.UtcNow,
            });
            db.Users.Add(new User
            {
                Id = Guid.NewGuid(),
                Email = "installateur@wattzicht.nl",
                Role = UserRole.Installer,
                InstallerId = DbSeeder.TripleEnergieId,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        await using var services = Bouw("Production", new Dictionary<string, string?>(), dbNaam);
        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db2 = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rij = await db2.Installers.IgnoreQueryFilters().SingleAsync(i => i.Id == DbSeeder.TripleEnergieId);

        Assert.Equal("Triple Energie", rij.Name);
        Assert.Equal(DbSeeder.TripleEnergieSlug, rij.Slug);
        Assert.Equal(DbSeeder.TripleEnergieLogoUrl, rij.LogoUrl);

        // Hernoemen en niet opnieuw aanmaken: anders staan er twee accounts naast elkaar en werkt
        // het wachtwoord dat er al op zat niet meer.
        var accounts = await db2.Users.IgnoreQueryFilters()
            .Where(u => u.Role == UserRole.Installer).Select(u => u.Email).ToListAsync();
        Assert.Equal([DbSeeder.InstallerEmail], accounts);
    }

    // ---- Het beoordelingsaccount voor Apple en Google ----
    //
    // Tot 03-12-2026 kreeg de reviewer van Google het demo-account mee. Dat account hangt aan
    // Seed:Demo, een schakelaar die bestaat om een verzonnen huishouden buiten het portal van een
    // installateur te houden en die op productie dus uit staat. Een beoordelingsaccount hoort daar
    // niet van af te hangen: zet iemand die schakelaar om, dan staat de reviewer voor een dichte deur.

    [Fact]
    public async Task Het_beoordelingsaccount_komt_er_ook_als_de_demo_uit_staat()
    {
        await using var services = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:Demo"] = "false",
            ["Seed:ReviewPassword"] = "een-echt-ingesteld-wachtwoord",
        });

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var account = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == DbSeeder.ReviewEmail);
        Assert.Equal(UserRole.Resident, account.Role);
        Assert.Equal(DbSeeder.ReviewHouseholdId, account.HouseholdId);

        // En met apparaten, anders kijkt de reviewer naar een leeg dashboard.
        Assert.Equal(3, await db.Devices.IgnoreQueryFilters()
            .CountAsync(d => d.HouseholdId == DbSeeder.ReviewHouseholdId));
        Assert.False(await db.Households.IgnoreQueryFilters()
            .AnyAsync(h => h.Id == DbSeeder.DemoHouseholdId), "de demo-woning hoort hier niet te staan");
    }

    [Fact]
    public async Task Een_beoordelingsaccount_dat_er_al_staat_wordt_niet_nog_eens_aangemaakt()
    {
        // Precies de situatie op productie: het account stond er al sinds 01-12-2026, met een eigen
        // woning-id en niet de vaste id uit de seeder. Een toets op alleen die id ziet hem niet en
        // loopt door naar het aanmaken, waarna de unieke index op het e-mailadres de seeder opblaast
        // tijdens het opstarten.
        var naam = Guid.NewGuid().ToString();
        var instellingen = new Dictionary<string, string?>
        {
            ["Seed:ReviewPassword"] = "een-echt-ingesteld-wachtwoord",
        };

        await using (var eerste = Bouw("Production", instellingen, naam))
        {
            await DbSeeder.SeedAsync(eerste);

            // Zet hem op een andere woning, zoals op productie.
            using var voorbereiden = eerste.CreateScope();
            var db0 = voorbereiden.ServiceProvider.GetRequiredService<AppDbContext>();
            var woning = await db0.Households.IgnoreQueryFilters()
                .SingleAsync(h => h.Id == DbSeeder.ReviewHouseholdId);
            var account = await db0.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == DbSeeder.ReviewEmail);
            var andere = new Household
            {
                Id = Guid.NewGuid(), Name = "Proefwoning App Review", InstallerId = woning.InstallerId,
                InstallerAccessGranted = false, CreatedAt = woning.CreatedAt
            };
            db0.Households.Add(andere);
            account.HouseholdId = andere.Id;
            db0.Households.Remove(woning);
            await db0.SaveChangesAsync();
        }

        await using var tweede = Bouw("Production", instellingen, naam);
        await DbSeeder.SeedAsync(tweede);

        using var scope = tweede.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.Equal(1, await db.Users.IgnoreQueryFilters().CountAsync(u => u.Email == DbSeeder.ReviewEmail));
        Assert.False(await db.Households.IgnoreQueryFilters().AnyAsync(h => h.Id == DbSeeder.ReviewHouseholdId));
    }

    [Fact]
    public async Task Het_beoordelingsaccount_staat_meteen_als_bevestigd()
    {
        // Anders valt het onder de opruiming van onbevestigde accounts na een week. Dat zou nu nog
        // goed aflopen omdat die opruiming woningen met apparaten overslaat, maar daar wil je een
        // reviewer niet van af laten hangen: er gaat geen bevestigingsmail naar dit adres en er is
        // niemand die op een link kan klikken.
        await using var services = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:ReviewPassword"] = "een-echt-ingesteld-wachtwoord",
        });

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var account = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == DbSeeder.ReviewEmail);
        Assert.NotNull(account.EmailVerifiedAt);
    }

    [Fact]
    public async Task De_installateur_ziet_de_beoordelingswoning_niet_in_zijn_portal()
    {
        await using var services = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:ReviewPassword"] = "een-echt-ingesteld-wachtwoord",
        });

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var woning = await db.Households.IgnoreQueryFilters().SingleAsync(h => h.Id == DbSeeder.ReviewHouseholdId);
        Assert.False(woning.InstallerAccessGranted);
    }

    [Fact]
    public async Task Zonder_ingesteld_wachtwoord_komt_er_geen_beoordelingsaccount()
    {
        await using var services = Bouw("Production", new Dictionary<string, string?>());

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.False(await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == DbSeeder.ReviewEmail));
    }

    [Fact]
    public async Task Een_wachtwoord_uit_de_broncode_telt_niet_als_wachtwoord()
    {
        // Wie "Review1234!" invult denkt iets dicht te zetten maar laat het open: dat staat in deze
        // repo en in elke kopie ervan.
        await using var services = Bouw("Production", new Dictionary<string, string?>
        {
            ["Seed:ReviewPassword"] = "Review1234!",
        });

        await DbSeeder.SeedAsync(services);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.False(await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == DbSeeder.ReviewEmail));
    }

    [Fact]
    public async Task Een_tweede_ronde_maakt_geen_tweede_beoordelingsaccount()
    {
        var naam = Guid.NewGuid().ToString();
        var instellingen = new Dictionary<string, string?>
        {
            ["Seed:ReviewPassword"] = "een-echt-ingesteld-wachtwoord",
        };

        await using (var eerste = Bouw("Production", instellingen, naam)) await DbSeeder.SeedAsync(eerste);
        await using var tweede = Bouw("Production", instellingen, naam);
        await DbSeeder.SeedAsync(tweede);

        using var scope = tweede.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.Equal(1, await db.Users.IgnoreQueryFilters().CountAsync(u => u.Email == DbSeeder.ReviewEmail));
        Assert.Equal(3, await db.Devices.IgnoreQueryFilters()
            .CountAsync(d => d.HouseholdId == DbSeeder.ReviewHouseholdId));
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
