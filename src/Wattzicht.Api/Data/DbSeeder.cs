using Microsoft.EntityFrameworkCore;
using Wattzicht.Api.Services;
using Wattzicht.Shared;

namespace Wattzicht.Api.Data;

/// <summary>
/// Zet de basisdata klaar: een voorbeeldinstallateur en een installateursaccount. Idempotent:
/// bestaande rijen worden niet overschreven, op de identiteit van die voorbeeldinstallateur na.
///
/// Dat voorbeeld heette tot 01-12-2026 "Triple Energie", met hun echte naam, hun plaats, hun
/// logo van hun eigen site en een adres op hun eigen domein. Dat is een bestaand bedrijf dat
/// niets getekend heeft. Het stond daardoor niet alleen in onze database maar ook op de
/// installateurspagina van de site, en in november kwam elke woning zonder installateurscode
/// bij hen terecht: 144 stuks van mensen die hen nooit gezien hadden.
///
/// Nu staat er een naam waar niemand in kan trappen. De rij houdt zijn oude sleutel, zodat de
/// demo-woning en het beheeraccount die eraan hangen blijven werken en er geen wees ontstaat.
///
/// Wachtwoorden komen uit configuratie (<c>Seed:AdminPassword</c>, <c>Seed:InstallerPassword</c>,
/// <c>Seed:DemoPassword</c>) en het adres van de beheerder uit <c>Seed:AdminAccount</c>. Buiten
/// Development is er geen terugvaloptie: staat een wachtwoord niet ingesteld, dan maken we dat account
/// niet aan. Anders zou er op de productieserver een beheerder klaarstaan met een wachtwoord dat in
/// deze broncode te lezen is. Wie zo'n broncode-wachtwoord alsnog als instelling invult krijgt hetzelfde
/// antwoord: dat is geen wachtwoord meer, het staat in de git-geschiedenis.
///
/// Het demo-huishouden met Demo-apparaten (een gesimuleerde dagcurve) hoort bij ontwikkelen en
/// demonstreren, niet bij de echte klanten van een installateur. Het komt er daarom alleen bij als
/// <c>Seed:Demo</c> aan staat; buiten Development staat dat uit.
/// </summary>
public static class DbSeeder
{
    /// <summary>
    /// De voorbeeldinstallateur. Dezelfde sleutel als vroeger met opzet: op productie hangt hier
    /// de demo-woning aan, en die moet blijven werken voor de beoordelaars van de appwinkels.
    /// </summary>
    public static readonly Guid VoorbeeldInstallateurId = new("11111111-1111-4111-8111-111111111111");
    public static readonly Guid DemoHouseholdId = new("22222222-2222-4222-8222-222222222222");

    public const string VoorbeeldInstallateurSlug = "voorbeeld";
    public const string VoorbeeldInstallateurNaam = "Voorbeeld Installatietechniek";
    public const string DemoEmail = "demo@wattzicht.nl";

    /// <summary>
    /// Het installateursaccount om mee te oefenen. Op ons eigen domein: een adres op het domein
    /// van een echt bedrijf hoort niet in onze seed te staan.
    /// </summary>
    public const string InstallerEmail = "installateur@wattzicht.nl";

    /// <summary>
    /// Het beheeraccount van Wattzicht zelf als er niets is ingesteld. Een ander adres kies je met
    /// <c>Seed:AdminAccount</c>; het wachtwoord komt uit <c>Seed:AdminPassword</c>.
    /// </summary>
    public const string AdminEmail = "admin@wattzicht.nl";

    /// <summary>
    /// Wachtwoorden die ooit als terugvaloptie in deze broncode stonden. Wie ze alsnog als instelling
    /// invult, denkt iets dicht te zetten maar laat het open: ze staan in de git-geschiedenis en in elke
    /// kopie van deze repo. Buiten Development weigeren we ze daarom.
    /// </summary>
    private static readonly string[] BekendeWachtwoorden = ["Admin123!", "Installateur123!", "Demo1234!"];


    public static async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
        var protector = scope.ServiceProvider.GetRequiredService<CredentialProtector>();
        var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var env = scope.ServiceProvider.GetRequiredService<IHostEnvironment>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DbSeeder");

        var now = DateTimeOffset.UtcNow;

        // Alleen tijdens ontwikkelen mogen de vaste wachtwoorden uit deze broncode gelden.
        var devFallback = env.IsDevelopment();
        var metDemo = config.GetValue("Seed:Demo", devFallback);

        var installer = await db.Installers.FirstOrDefaultAsync(i => i.Id == VoorbeeldInstallateurId, ct);
        if (installer is null)
        {
            installer = new Installer
            {
                Id = VoorbeeldInstallateurId,
                Name = VoorbeeldInstallateurNaam,
                Slug = VoorbeeldInstallateurSlug,
                PrimaryColor = "#0F172A",
                AccentColor = "#F59E0B",
                // Geen offertelink en geen logo: die horen bij een bedrijf dat echt bestaat.
                City = "Enschede",
                ApprovedAt = now,
                CreatedAt = now
            };
            db.Installers.Add(installer);
            await db.SaveChangesAsync(ct); // installer eerst, zodat FK's van users/households kloppen
            logger.LogInformation("Voorbeeldinstallateur aangemaakt");
        }
        else if (installer.Slug != VoorbeeldInstallateurSlug)
        {
            // De enige plek waar deze seeder een bestaande rij wel overschrijft. Op de servers waar
            // hier nog Triple Energie staat moet die naam, dat logo en die offertelink weg, en dat
            // kan niet wachten tot iemand er met de hand bij gaat.
            installer.Name = VoorbeeldInstallateurNaam;
            installer.Slug = VoorbeeldInstallateurSlug;
            installer.LogoUrl = null;
            installer.QuoteUrl = null;
            installer.ContactEmail = null;
            installer.ApprovedAt ??= installer.CreatedAt;
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Voorbeeldinstallateur hernoemd; de oude naam en het oude logo zijn weg.");
        }
        else
        {
            installer.ApprovedAt ??= installer.CreatedAt;
            await db.SaveChangesAsync(ct);
        }

        await VerwijderOudVoorbeeldaccountAsync(db, logger, ct);

        var installerPassword = Wachtwoord(config, "Seed:InstallerPassword", "Installateur123!", devFallback, logger, InstallerEmail);
        await ZetWachtwoordOpnieuwAsync(db, InstallerEmail, installerPassword is null ? null : Ingesteld(config, "Seed:InstallerPassword"), hasher, logger, ct);
        if (!await db.Users.AnyAsync(u => u.Email == InstallerEmail, ct))
        {
            if (installerPassword is null)
            {
                logger.LogWarning("Installateursaccount {Email} niet aangemaakt: Seed:InstallerPassword staat niet (bruikbaar) ingesteld.", InstallerEmail);
            }
            else
            {
                db.Users.Add(new User
                {
                    Id = Guid.NewGuid(),
                    Email = InstallerEmail,
                    PasswordHash = hasher.Hash(installerPassword),
                    Role = UserRole.Installer,
                    InstallerId = installer.Id,
                    CreatedAt = now
                });
            }
        }

        // Beheerder van Wattzicht zelf. Hij hangt aan de installateur die Wattzicht zelf is, omdat
        // elke gebruiker er een nodig heeft; zijn rol bepaalt wat hij ziet: alles, dwars door de
        // tenantgrens heen. Zie AdminEndpoints en SysteemInstallateur.
        // Het adres van de beheerder mag je zelf kiezen; zonder instelling blijft het admin@wattzicht.nl.
        var adminEmail = (Ingesteld(config, "Seed:AdminAccount") ?? AdminEmail).Trim().ToLowerInvariant();
        var adminPassword = Wachtwoord(config, "Seed:AdminPassword", "Admin123!", devFallback, logger, adminEmail);
        await ZetWachtwoordOpnieuwAsync(db, adminEmail, adminPassword is null ? null : Ingesteld(config, "Seed:AdminPassword"), hasher, logger, ct);
        if (!await db.Users.AnyAsync(u => u.Email == adminEmail, ct))
        {
            if (adminPassword is null)
            {
                logger.LogWarning("Beheeraccount {Email} niet aangemaakt: Seed:AdminPassword staat niet (bruikbaar) ingesteld. "
                                  + "Zet die variabele en herstart; een beheerder met een wachtwoord uit de broncode zetten we niet klaar.", adminEmail);
            }
            else
            {
                db.Users.Add(new User
                {
                    Id = Guid.NewGuid(),
                    Email = adminEmail,
                    PasswordHash = hasher.Hash(adminPassword),
                    Role = UserRole.Admin,
                    InstallerId = installer.Id,
                    CreatedAt = now
                });
                logger.LogInformation("Beheeraccount {Email} aangemaakt.", adminEmail);
            }
        }

        // Het wachtwoord van een al bestaande demo-woning volgt de instelling, net als bij de
        // beheerder, en dat moet ook gebeuren als Seed:Demo uit staat. Op productie staat die uit
        // terwijl de demo-woning er wel is: zonder deze regel bleef het wachtwoord staan waarmee
        // de woning ooit is aangemaakt, en wees Seed:DemoPassword naar iets wat nergens op inlogde.
        // Dat was precies het wachtwoord dat de reviewer van Google Play meekreeg.
        var demoPassword = Wachtwoord(config, "Seed:DemoPassword", "Demo1234!", devFallback, logger, DemoEmail);
        await ZetWachtwoordOpnieuwAsync(db, DemoEmail, demoPassword is null ? null : Ingesteld(config, "Seed:DemoPassword"), hasher, logger, ct);

        if (!metDemo)
        {
            // Geen demo-woning op een echte omgeving: een installateur moet in zijn portal alleen zijn
            // eigen klanten zien, niet een huishouden met een verzonnen dagcurve ertussen.
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Demo-huishouden overgeslagen (Seed:Demo staat uit).");
            return;
        }

        if (demoPassword is null)
        {
            await db.SaveChangesAsync(ct);
            logger.LogWarning("Demo-huishouden overgeslagen: Seed:Demo staat aan maar Seed:DemoPassword niet ingesteld.");
            return;
        }

        var household = await db.Households.FirstOrDefaultAsync(h => h.Id == DemoHouseholdId, ct);
        if (household is null)
        {
            household = new Household
            {
                Id = DemoHouseholdId,
                Name = "Demo-woning Enschede",
                PostalCode = "7511",
                City = "Enschede",
                InstallerId = installer.Id,
                InstallerAccessGranted = true, // demo: zichtbaar in het portal
                InstallerAccessChangedAt = now,
                CreatedAt = now
            };
            db.Households.Add(household);

            db.Users.Add(new User
            {
                Id = Guid.NewGuid(),
                Email = DemoEmail,
                PasswordHash = hasher.Hash(demoPassword),
                Role = UserRole.Resident,
                HouseholdId = household.Id,
                InstallerId = installer.Id,
                CreatedAt = now
            });

            db.Tariffs.Add(new Tariff
            {
                Id = Guid.NewGuid(),
                HouseholdId = household.Id,
                ValidFrom = new DateOnly(2025, 1, 1),
                ImportPricePerKwh = 0.28m,
                ExportPricePerKwh = 0.08m,
                IsDynamic = false,
                PublicChargingPricePerKwh = 0.59m
            });

            var demoCredentials = protector.Protect(new Dictionary<string, string> { ["mode"] = "demo" });

            db.Devices.AddRange(
                new Device
                {
                    Id = Guid.NewGuid(),
                    HouseholdId = household.Id,
                    Type = DeviceType.Inverter,
                    Brand = DeviceBrand.Demo,
                    Name = "Demo omvormer 4,2 kWp",
                    ExternalId = "DEMO-INV-001",
                    EncryptedCredentials = demoCredentials,
                    CreatedAt = now
                },
                new Device
                {
                    Id = Guid.NewGuid(),
                    HouseholdId = household.Id,
                    Type = DeviceType.Battery,
                    Brand = DeviceBrand.Demo,
                    Name = "Demo thuisbatterij 5 kWh",
                    ExternalId = "DEMO-BAT-001",
                    EncryptedCredentials = demoCredentials,
                    CreatedAt = now
                },
                new Device
                {
                    Id = Guid.NewGuid(),
                    HouseholdId = household.Id,
                    Type = DeviceType.Charger,
                    Brand = DeviceBrand.Demo,
                    Name = "Demo laadpaal 11 kW",
                    ExternalId = "DEMO-CHG-001",
                    EncryptedCredentials = demoCredentials,
                    CreatedAt = now
                });

            logger.LogInformation("Demo-huishouden met Demo-apparaten aangemaakt ({Email})", DemoEmail);
        }
        else if (household.InstallerAccessChangedAt is null)
        {
            // Bestaande demo-woning van vóór de toestemmingsregel: zichtbaar houden in het portal.
            household.InstallerAccessGranted = true;
            household.InstallerAccessChangedAt = now;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Zet het wachtwoord van een al bestaand seed-account opnieuw als er er een is ingesteld. Nodig
    /// omdat de vorige versie van deze seeder op elke omgeving een beheerder aanmaakte met een
    /// wachtwoord uit de broncode: dat account staat dan al in de database en gaat niet weg door de
    /// regel hierboven. Zet je de variabele, dan is dat bekende wachtwoord na een herstart weg.
    /// Alleen bij een expliciet ingestelde waarde, zodat de terugvaloptie in Development niets overschrijft.
    /// </summary>
    private static async Task ZetWachtwoordOpnieuwAsync(AppDbContext db, string email, string? ingesteld,
        PasswordHasher hasher, ILogger logger, CancellationToken ct)
    {
        if (ingesteld is null) return;
        var user = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Email == email, ct);
        if (user is null) return;

        // De hash heeft een eigen salt, dus twee hashes van hetzelfde wachtwoord zijn nooit gelijk:
        // vergelijken gaat met Verify, anders zou dit bij elke herstart opnieuw schrijven.
        if (hasher.Verify(ingesteld, user.PasswordHash)) return;

        user.PasswordHash = hasher.Hash(ingesteld);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Wachtwoord van {Email} opnieuw gezet uit de configuratie.", email);
    }

    /// <summary>De expliciet ingestelde waarde, of <c>null</c> bij een ontbrekende of lege instelling.</summary>
    private static string? Ingesteld(IConfiguration config, string key) =>
        string.IsNullOrWhiteSpace(config[key]) ? null : config[key];

    /// <summary>
    /// Het ingestelde wachtwoord, of <c>null</c> als het ontbreekt en er geen terugvaloptie mag gelden.
    /// Een lege env-variabele telt als niet gezet; compose geeft die namelijk leeg door zodra je hem
    /// vergeet te vullen, en juist dan mag er geen wachtwoord uit deze broncode gelden.
    /// </summary>
    /// <summary>
    /// Haalt het oefenaccount weg dat op het domein van een echt bedrijf stond.
    ///
    /// Tot 01-12-2026 heette dat account <c>installateur@triple-energie.nl</c>. Het hoorde bij de
    /// voorbeeldinstallateur, maar het adres is van een bestaand bedrijf dat hier niets mee te maken
    /// heeft. Hernoemen kon niet: de seeder maakt inmiddels hetzelfde account aan op ons eigen
    /// domein, en op het e-mailadres zit een unieke index.
    ///
    /// Bewust zo smal mogelijk. Precies dat ene adres, alleen als er geen woning aan hangt en alleen
    /// als de vervanger er al staat. Een seeder die accounts opruimt op een ruimere voorwaarde is
    /// een seeder die op een slechte dag de verkeerde weggooit.
    /// </summary>
    private static async Task VerwijderOudVoorbeeldaccountAsync(
        AppDbContext db, ILogger logger, CancellationToken ct)
    {
        const string oud = "installateur@triple-energie.nl";

        var account = await db.Users.IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.Email == oud && u.HouseholdId == null, ct);
        if (account is null) return;

        if (!await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == InstallerEmail, ct))
        {
            logger.LogWarning("Oud account {Email} blijft staan: de vervanger op ons eigen domein bestaat nog niet.", oud);
            return;
        }

        db.Users.Remove(account);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Oud installateursaccount {Email} verwijderd; {Nieuw} heeft het overgenomen.", oud, InstallerEmail);
    }

    private static string? Wachtwoord(IConfiguration config, string key, string devFallbackWaarde, bool devFallback,
        ILogger logger, string email)
    {
        var value = config[key];
        if (string.IsNullOrWhiteSpace(value)) return devFallback ? devFallbackWaarde : null;

        if (!devFallback && BekendeWachtwoorden.Contains(value, StringComparer.Ordinal))
        {
            logger.LogError("{Key} staat op een wachtwoord dat in onze eigen broncode en git-geschiedenis staat. "
                            + "Het account {Email} is daarmee niet beschermd; kies een eigen wachtwoord en herstart.", key, email);
            return null;
        }

        return value;
    }
}
