using Microsoft.EntityFrameworkCore;

namespace Wattzicht.Api.Data;

/// <summary>
/// Kleine, idempotente schema-aanpassingen voor databases die al met EnsureCreated zijn aangemaakt.
/// EnsureCreated doet niets als de database al bestaat; deze stappen voegen nieuwe kolommen en tabellen toe.
/// Elke stap mag vaker draaien. Vervang dit door EF-migraties zodra die in de repo staan.
/// </summary>
public static class SchemaUpgrades
{
    private static readonly string[] Steps =
    [
        // 2026-11: wanneer de geschiedenis bij de fabrikant is opgehaald.
        """ALTER TABLE devices ADD COLUMN IF NOT EXISTS "PvHistorieOpgehaaldAt" timestamp with time zone NULL""",

        // 2026-11: de dagopbrengst zoals het apparaat hem zelf meldt.
        """ALTER TABLE devices ADD COLUMN IF NOT EXISTS "PvTodayDate" date NULL""",
        """ALTER TABLE devices ADD COLUMN IF NOT EXISTS "PvTodayWh" double precision NULL""",

        // 2026-11: de melding dat morgen een zonnig blok heeft.
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "NotifyZonMorgen" boolean NOT NULL DEFAULT true""",
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "LastZonMorgenPushAt" timestamp with time zone NULL""",

        // 2026-11: de opwekteller per apparaat, voor een dagtotaal dat niet van de meetfrequentie afhangt.
        """ALTER TABLE devices ADD COLUMN IF NOT EXISTS "PvCounterDate" date NULL""",
        """ALTER TABLE devices ADD COLUMN IF NOT EXISTS "PvCounterStartWh" double precision NULL""",
        """ALTER TABLE devices ADD COLUMN IF NOT EXISTS "PvCounterLastWh" double precision NULL""",

        // 2026-11: de laatste stand per paneel, voor het panelenscherm.
        """ALTER TABLE devices ADD COLUMN IF NOT EXISTS "PanelsJson" text NULL""",
        """ALTER TABLE devices ADD COLUMN IF NOT EXISTS "PanelsUpdatedAt" timestamp with time zone NULL""",

        // 2026-11: het aantal panelen zoals de omvormer het meldt.
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "PvPanelCount" integer NULL""",

        // 2026-11: documenten waar het inlezen niets uit haalde, dertig dagen bewaard.
        """
        CREATE TABLE IF NOT EXISTS failed_imports (
            "Id" uuid NOT NULL PRIMARY KEY,
            "HouseholdId" uuid NOT NULL REFERENCES households ("Id") ON DELETE CASCADE,
            "FileName" character varying(200) NOT NULL,
            "Text" text NOT NULL,
            "CreatedAt" timestamp with time zone NOT NULL,
            "ExpiresAt" timestamp with time zone NOT NULL
        )
        """,
        """CREATE INDEX IF NOT EXISTS ix_failed_imports_created ON failed_imports ("CreatedAt")""",

        // 2026-11: wat de leverancier per maand zegt dat er van en naar het net ging.
        """
        CREATE TABLE IF NOT EXISTS supplier_usage (
            "Id" uuid NOT NULL PRIMARY KEY,
            "HouseholdId" uuid NOT NULL REFERENCES households ("Id") ON DELETE CASCADE,
            "Month" date NOT NULL,
            "ImportKwh" double precision NOT NULL,
            "ExportKwh" double precision NULL,
            "CreatedAt" timestamp with time zone NOT NULL,
            "UpdatedAt" timestamp with time zone NOT NULL
        )
        """,
        """CREATE UNIQUE INDEX IF NOT EXISTS ix_supplier_usage_household_month ON supplier_usage ("HouseholdId", "Month")""",

        // 2026-11: toestemming om een laadpaal te starten en te pauzeren (standaard uit).
        """ALTER TABLE devices ADD COLUMN IF NOT EXISTS "SturenToegestaan" boolean NOT NULL DEFAULT false""",

        // 2026-11: het maandbericht.
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "NotifyMonthly" boolean NOT NULL DEFAULT true""",
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "LastMonthlyPushAt" timestamp with time zone NULL""",

        // 2026-11: wanneer we voor het laatst meldden dat de panelen te weinig leveren.
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "LastPerformancePushAt" timestamp with time zone NULL""",

        // 2026-11: piekvermogen van de panelen, voor de zonverwachting in kilowatturen.
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "PvPeakKw" double precision NULL""",

        // 2026-11: dagen die uit een export van de fabrikant komen in plaats van uit onze metingen.
        """ALTER TABLE daily_summaries ADD COLUMN IF NOT EXISTS "ImportedAt" timestamp with time zone NULL""",

        // 2026-11: de taal van de bewoner (nl, en, tr), voor meldingen die niet uit een verzoek komen.
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "Taal" character varying(5) NOT NULL DEFAULT 'nl'""",

        // 2026-10: toestemming bewoner voor meekijken door de installateur (standaard uit).
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "InstallerAccessGranted" boolean NOT NULL DEFAULT false""",
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "InstallerAccessChangedAt" timestamp with time zone NULL""",

        // 2026-10: logboek van inzage door de installateur.
        """
        CREATE TABLE IF NOT EXISTS installer_access_log (
            "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
            "HouseholdId" uuid NOT NULL REFERENCES households ("Id") ON DELETE CASCADE,
            "InstallerId" uuid NOT NULL,
            "UserId" uuid NOT NULL,
            "Action" character varying(40) NOT NULL,
            "At" timestamp with time zone NOT NULL
        )
        """,
        """CREATE INDEX IF NOT EXISTS ix_installer_access_log_household_at ON installer_access_log ("HouseholdId", "At")""",

        // 2026-10: pushmeldingen.
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "NotifyAlerts" boolean NOT NULL DEFAULT true""",
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "NotifySurplus" boolean NOT NULL DEFAULT true""",
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "LastSurplusPushAt" timestamp with time zone NULL""",
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "LastAlertPushAt" timestamp with time zone NULL""",

        // 2026-11: melding vlak voor het slimme laadmoment.
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "NotifySmartMoment" boolean NOT NULL DEFAULT true""",
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "LastSmartMomentPushAt" timestamp with time zone NULL""",
        """
        CREATE TABLE IF NOT EXISTS push_devices (
            "Id" uuid NOT NULL PRIMARY KEY,
            "HouseholdId" uuid NOT NULL REFERENCES households ("Id") ON DELETE CASCADE,
            "Token" character varying(4096) NOT NULL,
            "Platform" character varying(20) NOT NULL,
            "CreatedAt" timestamp with time zone NOT NULL,
            "LastSeenAt" timestamp with time zone NOT NULL
        )
        """,
        """CREATE UNIQUE INDEX IF NOT EXISTS ix_push_devices_token ON push_devices ("Token")""",
        """CREATE INDEX IF NOT EXISTS ix_push_devices_household ON push_devices ("HouseholdId")""",

        // 2026-10: prestatiecheck (weerdata).
        """ALTER TABLE daily_summaries ADD COLUMN IF NOT EXISTS "IrradianceKwhM2" double precision NULL""",
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "Latitude" double precision NULL""",
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "Longitude" double precision NULL""",

        // 2026-10: terugleverkosten van de leverancier per kWh.
        """ALTER TABLE tariffs ADD COLUMN IF NOT EXISTS "FeedInCostPerKwh" numeric(10,4) NOT NULL DEFAULT 0""",

        // 2026-11: installateurs kunnen zich zelf aanmelden en worden daarna goedgekeurd.
        """ALTER TABLE installers ADD COLUMN IF NOT EXISTS "ContactPerson" character varying(200) NULL""",
        """ALTER TABLE installers ADD COLUMN IF NOT EXISTS "City" character varying(120) NULL""",
        """ALTER TABLE installers ADD COLUMN IF NOT EXISTS "CustomerCount" integer NULL""",
        """ALTER TABLE installers ADD COLUMN IF NOT EXISTS "ApprovedAt" timestamp with time zone NULL""",
        // Wat er al stond toen deze kolom erbij kwam is bestaand werk en dus goedgekeurd. De datum
        // hoort hier bij: deze lijst draait bij ELKE start, en zonder die grens keurde hij elke
        // wachtende aanmelding bij de eerstvolgende deploy stilletjes goed. Precies wat de
        // goedkeuring moest tegenhouden: wie zich aanmeldt als installateur kon zo klanten naar
        // zijn eigen portal trekken. Gevonden op 21-11-2026, toen een installateur die bewust niet
        // goedgekeurd was er binnen een minuut een stempel bij had.
        """UPDATE installers SET "ApprovedAt" = "CreatedAt" WHERE "ApprovedAt" IS NULL AND "CreatedAt" < '2026-11-01'""",

        // 2026-11: abonnementskeuze van de bewoner (alleen vastleggen; er wordt nog niets afgeschreven).
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "Plan" character varying(20) NOT NULL DEFAULT 'installer'""",
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "PlanChosenAt" timestamp with time zone NULL""",

        // 2026-11: abonnementen (Plus). Per woning precies één actieve rij.
        """
        CREATE TABLE IF NOT EXISTS subscriptions (
            "Id" uuid NOT NULL PRIMARY KEY,
            "HouseholdId" uuid NOT NULL REFERENCES households ("Id") ON DELETE CASCADE,
            "Source" character varying(20) NOT NULL,
            "ExternalId" character varying(255) NULL,
            "InstallerId" uuid NULL,
            "Status" character varying(20) NOT NULL,
            "StartsAt" timestamp with time zone NOT NULL,
            "EndsAt" timestamp with time zone NULL,
            "CreatedAt" timestamp with time zone NOT NULL,
            "TrialReminderSentAt" timestamp with time zone NULL
        )
        """,
        """CREATE INDEX IF NOT EXISTS ix_subscriptions_household_status ON subscriptions ("HouseholdId", "Status")""",
        """CREATE INDEX IF NOT EXISTS ix_subscriptions_external ON subscriptions ("ExternalId")""",
        // De regel die ertoe doet: nooit twee actieve rijen voor dezelfde woning. Dat zou betekenen
        // dat twee partijen voor hetzelfde huishouden betalen. Een gedeeltelijke unieke index laat
        // afgelopen periodes gewoon staan als geschiedenis.
        """CREATE UNIQUE INDEX IF NOT EXISTS ux_subscriptions_een_actief ON subscriptions ("HouseholdId") WHERE "Status" = 'active'""",

        // 2026-11: wat een installateur betaalt. Bestaande installateurs staan op free; dat is de
        // afspraak met Triple Energie en voor de rest is er nog niets afgesproken.
        """ALTER TABLE installers ADD COLUMN IF NOT EXISTS "BillingMode" character varying(20) NOT NULL DEFAULT 'free'""",
        """ALTER TABLE installers ADD COLUMN IF NOT EXISTS "PricePerHousehold" numeric(10,2) NOT NULL DEFAULT 1.25""",

        // 2026-11: LaadCash-promotie.
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "LaadcashLinkedAt" timestamp with time zone NULL""",
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "LaadcashOptOut" boolean NOT NULL DEFAULT false""",
        """
        CREATE TABLE IF NOT EXISTS promo_events (
            "Id" uuid NOT NULL PRIMARY KEY,
            "HouseholdId" uuid NOT NULL REFERENCES households ("Id") ON DELETE CASCADE,
            "Campaign" character varying(40) NOT NULL,
            "Channel" character varying(20) NOT NULL,
            "Action" character varying(20) NOT NULL,
            "SentAt" timestamp with time zone NOT NULL
        )
        """,
        """CREATE INDEX IF NOT EXISTS ix_promo_events_woning ON promo_events ("HouseholdId", "Campaign", "Channel", "SentAt")""",

        // 2026-11: tarieven per leverancier. Vanaf 2027 stopt de saldering en verschilt het per
        // leverancier wat je voor teruglevering krijgt en wat hij ervoor rekent.
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "SupplierName" character varying(100) NULL""",
        """
        CREATE TABLE IF NOT EXISTS supplier_tariffs (
            "Id" uuid NOT NULL PRIMARY KEY,
            "Supplier" character varying(100) NOT NULL,
            "ValidFrom" date NOT NULL,
            "ExportPricePerKwh" numeric(10,4) NOT NULL,
            "FeedInCostPerKwh" numeric(10,4) NOT NULL,
            "Source" character varying(500) NULL,
            "CreatedAt" timestamp with time zone NOT NULL
        )
        """,
        """CREATE UNIQUE INDEX IF NOT EXISTS ux_supplier_tariffs ON supplier_tariffs ("Supplier", "ValidFrom")""",

        // 2026-11: maandopbrengsten die de bewoner zelf invult, voor wie geen export bij zijn
        // fabrikant kan krijgen.
        """
        CREATE TABLE IF NOT EXISTS monthly_history (
            "Id" uuid NOT NULL PRIMARY KEY,
            "HouseholdId" uuid NOT NULL REFERENCES households ("Id") ON DELETE CASCADE,
            "Year" integer NOT NULL,
            "Month" integer NOT NULL,
            "PvKwh" double precision NOT NULL,
            "UpdatedAt" timestamp with time zone NOT NULL
        )
        """,
        """CREATE UNIQUE INDEX IF NOT EXISTS ux_monthly_history ON monthly_history ("HouseholdId", "Year", "Month")""",

        // 2026-11: wanneer we de geladen kilowatturen bij LaadCash hebben opgehaald.
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "LaadcashLaaddataAt" timestamp with time zone NULL""",

        // 2026-11: bevestiging van het e-mailadres.
        """ALTER TABLE users ADD COLUMN IF NOT EXISTS "EmailVerifiedAt" timestamp with time zone NULL""",
        """ALTER TABLE users ADD COLUMN IF NOT EXISTS "VerifyTokenHash" character varying(64) NULL""",
        """ALTER TABLE users ADD COLUMN IF NOT EXISTS "VerifyTokenExpiresAt" timestamp with time zone NULL""",
        """ALTER TABLE users ADD COLUMN IF NOT EXISTS "VerifyMailSentAt" timestamp with time zone NULL""",
        """CREATE INDEX IF NOT EXISTS ix_users_verify_token ON users ("VerifyTokenHash")""",

        // 2026-12: sessies van een gebruiker kunnen intrekken (wachtwoord gewijzigd, account opgeëist).
        """ALTER TABLE users ADD COLUMN IF NOT EXISTS "TokenGeneration" integer NOT NULL DEFAULT 0""",

        // 2026-12: meerdere mensen in één woning. Wie eerst in de woning zat is de eigenaar.
        """ALTER TABLE users ADD COLUMN IF NOT EXISTS "HouseholdSince" timestamp with time zone NULL""",
        """
        CREATE TABLE IF NOT EXISTS household_invites (
            "Id" uuid NOT NULL PRIMARY KEY,
            "HouseholdId" uuid NOT NULL REFERENCES households ("Id") ON DELETE CASCADE,
            "CodeHash" character varying(64) NOT NULL,
            "CreatedByUserId" uuid NOT NULL,
            "CreatedAt" timestamp with time zone NOT NULL,
            "ExpiresAt" timestamp with time zone NOT NULL,
            "UsedAt" timestamp with time zone NULL,
            "UsedByUserId" uuid NULL
        )
        """,
        """CREATE UNIQUE INDEX IF NOT EXISTS "IX_household_invites_CodeHash" ON household_invites ("CodeHash")""",

        // 2026-12: wachtwoord vergeten. Eigen sleutel, los van de bevestigingssleutel, want die
        // twee mogen elkaar niet overschrijven.
        """ALTER TABLE users ADD COLUMN IF NOT EXISTS "ResetTokenHash" character varying(64) NULL""",
        """ALTER TABLE users ADD COLUMN IF NOT EXISTS "ResetTokenExpiresAt" timestamp with time zone NULL""",
        """ALTER TABLE users ADD COLUMN IF NOT EXISTS "ResetMailSentAt" timestamp with time zone NULL""",
        """CREATE INDEX IF NOT EXISTS ix_users_reset_token ON users ("ResetTokenHash")""",

        // Iedereen die er op de dag van invoeren al was telt als bevestigd. Zij hebben nooit een
        // mail kunnen krijgen, en wie bestaat mag niet buitengesloten of opgeruimd raken door een
        // eis die pas daarna is bedacht.
        """UPDATE users SET "EmailVerifiedAt" = "CreatedAt" WHERE "EmailVerifiedAt" IS NULL""",
        // 2026-12: wat bewoners en installateurs beter vinden kunnen.
        """
        CREATE TABLE IF NOT EXISTS feedback (
            "Id" uuid NOT NULL PRIMARY KEY,
            "HouseholdId" uuid NULL REFERENCES households ("Id") ON DELETE SET NULL,
            "UserId" uuid NULL,
            "Email" character varying(320) NULL,
            "Soort" integer NOT NULL DEFAULT 0,
            "Tekst" character varying(4000) NOT NULL,
            "Scherm" character varying(60) NULL,
            "AppVersie" character varying(40) NULL,
            "Platform" character varying(20) NULL,
            "Taal" character varying(5) NOT NULL DEFAULT 'nl',
            "Status" integer NOT NULL DEFAULT 0,
            "Notitie" character varying(4000) NULL,
            "CreatedAt" timestamp with time zone NOT NULL,
            "BehandeldAt" timestamp with time zone NULL,
            "TeruggekoppeldAt" timestamp with time zone NULL
        )
        """,
        """CREATE INDEX IF NOT EXISTS ix_feedback_created ON feedback ("CreatedAt")""",
        """CREATE INDEX IF NOT EXISTS ix_feedback_status ON feedback ("Status")""",

        // De energieadviseur (31-12-2026).
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "Bewoners" integer NULL""",

        // Slim laden (31-12-2026).
        """ALTER TABLE devices ADD COLUMN IF NOT EXISTS "SlimLaden" boolean NOT NULL DEFAULT false""",
        """ALTER TABLE devices ADD COLUMN IF NOT EXISTS "SlimLadenKwh" double precision NOT NULL DEFAULT 20""",
        """ALTER TABLE devices ADD COLUMN IF NOT EXISTS "SlimLadenKlaarOm" integer NOT NULL DEFAULT 420""",
        """ALTER TABLE devices ADD COLUMN IF NOT EXISTS "SlimLadenGepauzeerdAt" timestamp with time zone NULL""",
        """ALTER TABLE devices ADD COLUMN IF NOT EXISTS "SlimLadenOpdrachtAt" timestamp with time zone NULL""",
        """ALTER TABLE devices ADD COLUMN IF NOT EXISTS "SlimLadenOverslaanTot" timestamp with time zone NULL""",
        """ALTER TABLE devices ADD COLUMN IF NOT EXISTS "SlimLadenMelding" text NULL""",

        // Valse meldingen "wekt overdag niets op" van na zonsondergang (31-12-2026); zie AlertService.MinimaleZonshoogte.
        """UPDATE alerts SET "ResolvedAt" = now() WHERE "Type" = 1 AND "ResolvedAt" IS NULL AND "Since" BETWEEN '2026-12-31 14:30+00' AND '2026-12-31 15:00+00'""",

        // De laadvergoeding van LaadCash naast de besparing (31-12-2026).
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "LaadcashVerwachtEur" numeric(12,2) NULL""",
        """ALTER TABLE households ADD COLUMN IF NOT EXISTS "LaadcashUitbetaaldEur" numeric(12,2) NULL""",
    ];

    public static async Task ApplyAsync(AppDbContext db, CancellationToken ct = default)
    {
        foreach (var sql in Steps)
        {
            await db.Database.ExecuteSqlRawAsync(sql, ct);
        }
    }
}
