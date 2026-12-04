using Microsoft.EntityFrameworkCore;
using Wattzicht.Api.Services;
using Wattzicht.Shared;

namespace Wattzicht.Api.Data;

/// <summary>
/// Zet de basisdata klaar: installateur "Triple Energie" en een installateursaccount. Idempotent:
/// bestaande rijen worden niet overschreven.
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
    public static readonly Guid TripleEnergieId = new("11111111-1111-4111-8111-111111111111");
    public static readonly Guid DemoHouseholdId = new("22222222-2222-4222-8222-222222222222");

    public const string TripleEnergieSlug = "triple-energie";
    public const string DemoEmail = "demo@wattzicht.nl";
    public const string InstallerEmail = "installateur@triple-energie.nl";

    /// <summary>De woning en het account waarmee Apple en Google de app beoordelen.</summary>
    public static readonly Guid ReviewHouseholdId = new("33333333-3333-4333-8333-333333333333");
    public const string ReviewEmail = "appreview@wattzicht.nl";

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
    private static readonly string[] BekendeWachtwoorden =
        ["Admin123!", "Installateur123!", "Demo1234!", "Review1234!"];

    /// <summary>Logo van Triple Energie (van hun eigen site) tot ze er zelf een uploaden in het portal.</summary>
    public const string TripleEnergieLogoUrl = "https://www.triple-energie.nl/wp-content/uploads/2025/04/Triple-energie-logo-768x351.png";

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

        var installer = await db.Installers.FirstOrDefaultAsync(i => i.Id == TripleEnergieId, ct);
        if (installer is null)
        {
            installer = new Installer
            {
                Id = TripleEnergieId,
                Name = "Triple Energie",
                Slug = TripleEnergieSlug,
                PrimaryColor = "#0F172A",
                AccentColor = "#F59E0B",
                QuoteUrl = "https://www.triple-energie.nl/offerte",
                LogoUrl = TripleEnergieLogoUrl,
                ContactEmail = "info@triple-energie.nl",
                City = "Enschede",
                // De eerste installateur hoeft niet goedgekeurd te worden; die afspraak staat al.
                ApprovedAt = now,
                CreatedAt = now
            };
            db.Installers.Add(installer);
            await db.SaveChangesAsync(ct); // installer eerst, zodat FK's van users/households kloppen
            logger.LogInformation("Installateur Triple Energie aangemaakt");
        }
        else
        {
            // Op 01-12-2026 is deze rij een paar uur lang hernoemd naar een anonieme
            // voorbeeldinstallateur, op een verkeerde aanname: Triple Energie is de eerste
            // testinstallateur en hoort hier gewoon te staan. Op servers die in dat venster draaiden
            // staat de verkeerde naam nog. Dit zet hem terug en doet daarna niets meer.
            if (installer.Slug == "voorbeeld")
            {
                installer.Name = "Triple Energie";
                installer.Slug = TripleEnergieSlug;
                installer.ContactEmail = "info@triple-energie.nl";
                installer.QuoteUrl = "https://www.triple-energie.nl/offerte";
                logger.LogInformation("Installateur Triple Energie teruggezet na de naamswijziging van 01-12.");
            }

            if (string.IsNullOrEmpty(installer.LogoUrl)) installer.LogoUrl = TripleEnergieLogoUrl;
            installer.ApprovedAt ??= installer.CreatedAt;
            await db.SaveChangesAsync(ct);
        }

        await HerstelInstallateursaccountAsync(db, logger, ct);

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

        // Beheerder van Wattzicht zelf. Hij hangt administratief aan Triple Energie omdat elke
        // gebruiker een installateur nodig heeft, maar zijn rol bepaalt wat hij ziet: alles, dwars
        // door de tenantgrens heen. Zie AdminEndpoints.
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

        // Het beoordelingsaccount voor de appwinkels. Dit staat met opzet los van Seed:Demo: Apple en
        // Google willen allebei een werkende login om de app te kunnen beoordelen, en juist op de
        // omgeving waar zij kijken staat de demo-schakelaar uit. Tot nu toe kreeg de reviewer van
        // Google daarom het demo-account mee, een account dat afhangt van een schakelaar die ergens
        // anders voor bedoeld is; zet iemand die uit, dan staat de reviewer voor een dicht deur.
        await ZetBeoordelingsaccountAsync(db, config, hasher, protector, installer.Id, now,
            devFallback, logger, ct);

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
    /// Het account waarmee Apple en Google de app beoordelen: een woning met Demo-apparaten, zodat de
    /// reviewer een gevuld scherm ziet in plaats van een leeg dashboard.
    ///
    /// Drie dingen liggen hier vast.
    ///
    /// Het hangt niet aan <c>Seed:Demo</c>. Die schakelaar bestaat om een verzonnen huishouden buiten
    /// het portal van een installateur te houden en staat op productie dus uit, precies op de omgeving
    /// waar de reviewer kijkt.
    ///
    /// De installateur ziet deze woning niet: <c>InstallerAccessGranted</c> blijft uit. Een huishouden
    /// moet bij een installateur horen (de kolom is verplicht), maar zonder toestemming komt hij niet
    /// in hun portal te staan. Dat is de hele reden dat de demo-woning daar niet terecht mocht komen.
    ///
    /// Zonder <c>Seed:ReviewPassword</c> gebeurt er niets. Een beoordelingsaccount met een wachtwoord
    /// uit deze broncode is geen beoordelingsaccount maar een open deur: iedereen die de app downloadt
    /// kan die repo ook lezen.
    /// </summary>
    private static async Task ZetBeoordelingsaccountAsync(AppDbContext db, IConfiguration config,
        PasswordHasher hasher, CredentialProtector protector, Guid installerId, DateTimeOffset now,
        bool devFallback, ILogger logger, CancellationToken ct)
    {
        var wachtwoord = Wachtwoord(config, "Seed:ReviewPassword", "Review1234!", devFallback, logger, ReviewEmail);

        // Een bestaand account volgt de instelling, net als bij de beheerder. Anders blijft het
        // wachtwoord staan waarmee het ooit is aangemaakt en wijst de instelling naar niets.
        await ZetWachtwoordOpnieuwAsync(db, ReviewEmail, Ingesteld(config, "Seed:ReviewPassword"), hasher, logger, ct);

        if (wachtwoord is null)
        {
            logger.LogInformation("Beoordelingsaccount overgeslagen: Seed:ReviewPassword niet ingesteld.");
            return;
        }

        // Op het adres kijken en niet alleen op de woning-id. Op productie stond dit account er al
        // sinds 01-12-2026, met een eigen woning-id ("Proefwoning App Review") die niet de vaste id
        // hieronder is. Een toets op alleen die id ziet hem daardoor niet staan en loopt door naar de
        // regel die het account aanmaakt, en dan knalt de seeder op de unieke index van het
        // e-mailadres. Dat gebeurt tijdens het opstarten, dus de API zou er niet meer bovenop komen.
        //
        // Een bestaand account is hier geen probleem maar precies de bedoeling: het wachtwoord is
        // hierboven al bijgezet uit de configuratie, dus wie de instelling zet repareert daarmee ook
        // een account dat er al stond.
        if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == ReviewEmail, ct))
        {
            logger.LogInformation("Beoordelingsaccount stond er al ({Email}); alleen het wachtwoord volgt de instelling.", ReviewEmail);
            return;
        }

        if (await db.Households.IgnoreQueryFilters().AnyAsync(h => h.Id == ReviewHouseholdId, ct)) return;

        db.Households.Add(new Household
        {
            Id = ReviewHouseholdId,
            Name = "Beoordelingswoning",
            PostalCode = "7511",
            City = "Enschede",
            InstallerId = installerId,
            InstallerAccessGranted = false,
            InstallerAccessChangedAt = now,
            CreatedAt = now
        });

        db.Users.Add(new User
        {
            Id = Guid.NewGuid(),
            Email = ReviewEmail,
            PasswordHash = hasher.Hash(wachtwoord),
            Role = UserRole.Resident,
            HouseholdId = ReviewHouseholdId,
            InstallerId = installerId,
            CreatedAt = now,
            // Bevestigd, want wij maken dit account zelf aan: er gaat geen mail naartoe en er is
            // niemand die op een link kan klikken. Zonder dit staat het als onbevestigd in de
            // opruiming van na een week. Die zou het nu laten staan omdat er apparaten aan hangen,
            // maar dat is geluk en geen keuze: haal die apparaten weg en de reviewer staat midden in
            // zijn beoordeling voor een dichte deur.
            EmailVerifiedAt = now
        });

        db.Tariffs.Add(new Tariff
        {
            Id = Guid.NewGuid(),
            HouseholdId = ReviewHouseholdId,
            ValidFrom = new DateOnly(2025, 1, 1),
            ImportPricePerKwh = 0.28m,
            ExportPricePerKwh = 0.08m,
            IsDynamic = false,
            PublicChargingPricePerKwh = 0.59m
        });

        var credentials = protector.Protect(new Dictionary<string, string> { ["mode"] = "demo" });
        db.Devices.AddRange(
            new Device
            {
                Id = Guid.NewGuid(), HouseholdId = ReviewHouseholdId, Type = DeviceType.Inverter,
                Brand = DeviceBrand.Demo, Name = "Omvormer 4,2 kWp", ExternalId = "REVIEW-INV-001",
                EncryptedCredentials = credentials, CreatedAt = now
            },
            new Device
            {
                Id = Guid.NewGuid(), HouseholdId = ReviewHouseholdId, Type = DeviceType.Battery,
                Brand = DeviceBrand.Demo, Name = "Thuisbatterij 5 kWh", ExternalId = "REVIEW-BAT-001",
                EncryptedCredentials = credentials, CreatedAt = now
            },
            new Device
            {
                Id = Guid.NewGuid(), HouseholdId = ReviewHouseholdId, Type = DeviceType.Charger,
                Brand = DeviceBrand.Demo, Name = "Laadpaal 11 kW", ExternalId = "REVIEW-CHG-001",
                EncryptedCredentials = credentials, CreatedAt = now
            });

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Beoordelingsaccount voor de appwinkels aangemaakt ({Email}).", ReviewEmail);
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
    /// Zet het installateursaccount terug op zijn eigen adres.
    ///
    /// In datzelfde venster van 01-12-2026 is <c>installateur@triple-energie.nl</c> weggehaald en
    /// verving een account op ons eigen domein hem. Hernoemen in plaats van opnieuw aanmaken, zodat
    /// het wachtwoord dat er al op zit blijft werken en er geen tweede account naast komt te staan.
    ///
    /// Alleen als het eigen adres er niet meer is. Draait dit op een server die het venster nooit
    /// heeft meegemaakt, dan gebeurt er niets.
    /// </summary>
    private static async Task HerstelInstallateursaccountAsync(
        AppDbContext db, ILogger logger, CancellationToken ct)
    {
        const string tijdelijk = "installateur@wattzicht.nl";

        if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == InstallerEmail, ct)) return;

        var account = await db.Users.IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.Email == tijdelijk, ct);
        if (account is null) return;

        account.Email = InstallerEmail;
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Installateursaccount teruggezet op {Email}.", InstallerEmail);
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
