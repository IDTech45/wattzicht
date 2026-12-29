using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Wattzicht.Api.Data;
using Wattzicht.Api.Services;
using Wattzicht.Shared;

namespace Wattzicht.Api.Tests;

/// <summary>
/// Wachtwoord vergeten.
///
/// Aanleiding: wie zijn wachtwoord kwijt was kwam er niet meer in. Het scherm om je wachtwoord te
/// wijzigen bestond wel, maar daarvoor moet je ingelogd zijn, en dat is precies wat niet lukt.
///
/// Wat hier vastligt is vooral wat er niet mag. De aanvraag mag nooit verklappen of een adres bij
/// ons bestaat, want dan is dat formulier een manier om onze klantenlijst uit te lezen. Een
/// verlopen link mag niet alsnog werken, een gebruikte link mag geen tweede keer werken, en de
/// sleutel mag niet leesbaar in de database staan.
/// </summary>
public sealed class WachtwoordherstelTests
{
    private static readonly DateTimeOffset Nu = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Installateur = Guid.NewGuid();

    private readonly string _dbNaam = Guid.NewGuid().ToString();
    private readonly FakeTimeProvider _klok = new(Nu);
    private readonly PostVak _post = new();
    private readonly PasswordHasher _hasher = new();

    public WachtwoordherstelTests()
    {
        using var db = Db();
        db.Installers.Add(new Installer
        {
            Id = Installateur,
            Name = "Triple Energie",
            Slug = "triple-energie",
            ApprovedAt = Nu,
            CreatedAt = Nu,
        });
        db.SaveChanges();
    }

    [Fact]
    public async Task De_link_uit_de_mail_zet_een_nieuw_wachtwoord()
    {
        await using var db = Db();
        var gebruiker = await NieuweGebruiker(db);
        var oudeHash = gebruiker.PasswordHash;

        await Dienst(db).VraagAanAsync(gebruiker.Email, "https://wattzicht.nl", "nl");
        var (uitkomst, hersteld) = await Dienst(db).HerstelAsync(Sleutel(), "nieuwgeheim123");

        Assert.Equal(Wachtwoordherstel.Uitkomst.Gelukt, uitkomst);
        Assert.NotNull(hersteld);

        var na = await db.Users.FirstAsync(u => u.Id == gebruiker.Id);
        Assert.NotEqual(oudeHash, na.PasswordHash);
        Assert.True(new PasswordHasher().Verify("nieuwgeheim123", na.PasswordHash));
    }

    [Fact]
    public async Task Een_herstel_zet_alle_bestaande_sessies_buiten()
    {
        // Wie zijn wachtwoord kwijt is, is soms ook een token kwijt. Het token dat de aanvaller had
        // draagt generatie 0; na het herstel hoort de gebruiker op 1 te staan.
        await using var db = Db();
        var gebruiker = await NieuweGebruiker(db);
        Assert.Equal(0, gebruiker.TokenGeneration);

        await Dienst(db).VraagAanAsync(gebruiker.Email, "https://wattzicht.nl", "nl");
        await Dienst(db).HerstelAsync(Sleutel(), "nieuwgeheim123");

        var na = await db.Users.FirstAsync(u => u.Id == gebruiker.Id);
        Assert.Equal(1, na.TokenGeneration);
    }

    [Fact]
    public async Task De_sleutel_staat_niet_leesbaar_in_de_database()
    {
        await using var db = Db();
        var gebruiker = await NieuweGebruiker(db);

        await Dienst(db).VraagAanAsync(gebruiker.Email, "https://wattzicht.nl", "nl");

        var opgeslagen = (await db.Users.FirstAsync(u => u.Id == gebruiker.Id)).ResetTokenHash;
        Assert.NotNull(opgeslagen);
        Assert.NotEqual(Sleutel(), opgeslagen);
        Assert.Equal(Wachtwoordherstel.Hash(Sleutel()), opgeslagen);
    }

    /// <summary>
    /// De herstelsleutel en de bevestigingssleutel staan los van elkaar, en dat moet zo blijven.
    /// Deelden ze één veld, dan raakte wie zijn wachtwoord vergeet voordat hij zijn adres heeft
    /// bevestigd zijn bevestigingslink kwijt op het moment dat hij om hulp vraagt.
    /// </summary>
    [Fact]
    public async Task Een_herstelmail_laat_de_bevestigingssleutel_met_rust()
    {
        await using var db = Db();
        var gebruiker = await NieuweGebruiker(db);
        await new Emailbevestiging(db, _post, _klok, NullLogger<Emailbevestiging>.Instance)
            .VerstuurAsync(gebruiker, "https://api.wattzicht.nl", "nl");
        var bevestigingssleutel = (await db.Users.FirstAsync(u => u.Id == gebruiker.Id)).VerifyTokenHash;

        await Dienst(db).VraagAanAsync(gebruiker.Email, "https://wattzicht.nl", "nl");

        var na = await db.Users.FirstAsync(u => u.Id == gebruiker.Id);
        Assert.Equal(bevestigingssleutel, na.VerifyTokenHash);
        Assert.NotNull(na.ResetTokenHash);
        Assert.NotEqual(na.VerifyTokenHash, na.ResetTokenHash);
    }

    [Fact]
    public async Task Een_verlopen_link_werkt_niet_meer()
    {
        await using var db = Db();
        var gebruiker = await NieuweGebruiker(db);
        await Dienst(db).VraagAanAsync(gebruiker.Email, "https://wattzicht.nl", "nl");
        var sleutel = Sleutel();

        _klok.Advance(Wachtwoordherstel.Geldigheid + TimeSpan.FromMinutes(1));

        var (uitkomst, _) = await Dienst(db).HerstelAsync(sleutel, "nieuwgeheim123");
        Assert.Equal(Wachtwoordherstel.Uitkomst.SleutelDeugtNiet, uitkomst);
    }

    /// <summary>Eenmalig. Een doorgestuurde mail is anders maanden later nog een werkende sleutel.</summary>
    [Fact]
    public async Task Dezelfde_link_werkt_geen_tweede_keer()
    {
        await using var db = Db();
        var gebruiker = await NieuweGebruiker(db);
        await Dienst(db).VraagAanAsync(gebruiker.Email, "https://wattzicht.nl", "nl");
        var sleutel = Sleutel();

        Assert.Equal(Wachtwoordherstel.Uitkomst.Gelukt, (await Dienst(db).HerstelAsync(sleutel, "eerstegeheim1")).Uitkomst);
        Assert.Equal(Wachtwoordherstel.Uitkomst.SleutelDeugtNiet, (await Dienst(db).HerstelAsync(sleutel, "tweedegeheim2")).Uitkomst);

        // En het eerste wachtwoord blijft staan; de tweede poging heeft niets overschreven.
        var na = await db.Users.FirstAsync(u => u.Id == gebruiker.Id);
        Assert.True(new PasswordHasher().Verify("eerstegeheim1", na.PasswordHash));
    }

    [Fact]
    public async Task Een_te_kort_wachtwoord_wordt_geweigerd()
    {
        await using var db = Db();
        var gebruiker = await NieuweGebruiker(db);
        await Dienst(db).VraagAanAsync(gebruiker.Email, "https://wattzicht.nl", "nl");

        var (uitkomst, _) = await Dienst(db).HerstelAsync(Sleutel(), "kort");

        Assert.Equal(Wachtwoordherstel.Uitkomst.WachtwoordTeKort, uitkomst);

        // De sleutel mag daar niet door opgebrand raken: de bewoner moet het gewoon opnieuw
        // kunnen proberen met een langer wachtwoord.
        Assert.Equal(Wachtwoordherstel.Uitkomst.Gelukt, (await Dienst(db).HerstelAsync(Sleutel(), "ietslangers1")).Uitkomst);
    }

    [Fact]
    public async Task Een_onbekend_adres_levert_geen_mail_en_geen_fout_op()
    {
        await using var db = Db();
        await NieuweGebruiker(db);

        await Dienst(db).VraagAanAsync("bestaatniet@voorbeeld.nl", "https://wattzicht.nl", "nl");

        Assert.Null(_post.Laatste);
    }

    /// <summary>
    /// Wie met Google of Apple binnenkwam heeft geen wachtwoord. Een herstellink zou hem naar een
    /// scherm sturen waar hij iets instelt dat hij nooit gebruikt, maar stil blijven laat hem wachten
    /// op een mail die nooit komt (Murat Goncu, 29-12-2026): hij krijgt een uitleg zonder link.
    /// </summary>
    [Fact]
    public async Task Een_account_zonder_wachtwoord_krijgt_uitleg_in_plaats_van_een_herstellink()
    {
        await using var db = Db();
        var gebruiker = await NieuweGebruiker(db, "viagoogle@voorbeeld.nl");
        gebruiker.PasswordHash = string.Empty;
        await db.SaveChangesAsync();

        await Dienst(db).VraagAanAsync(gebruiker.Email, "https://wattzicht.nl", "tr");

        Assert.NotNull(_post.Laatste);
        var tekst = _post.Laatste!.Value.Tekst;
        Assert.Contains("Google", tekst);
        Assert.DoesNotContain("wachtwoord-herstellen", tekst);
        Assert.DoesNotContain("token=", tekst);
        Assert.Null((await db.Users.SingleAsync(u => u.Id == gebruiker.Id)).ResetTokenHash);

        // En ook die mail komt maar één keer per pauze.
        _post.Wis();
        await Dienst(db).VraagAanAsync(gebruiker.Email, "https://wattzicht.nl", "tr");
        Assert.Null(_post.Laatste);
    }

    /// <summary>
    /// Zonder pauze is dit formulier een knop waarmee een vreemde het postvak van iemand anders
    /// kan laten vollopen met mail van ons.
    /// </summary>
    [Fact]
    public async Task Twee_keer_snel_achter_elkaar_vragen_stuurt_maar_een_mail()
    {
        await using var db = Db();
        var gebruiker = await NieuweGebruiker(db);

        await Dienst(db).VraagAanAsync(gebruiker.Email, "https://wattzicht.nl", "nl");
        var eerste = _post.Laatste!.Value.Tekst;
        _post.Wis();

        await Dienst(db).VraagAanAsync(gebruiker.Email, "https://wattzicht.nl", "nl");
        Assert.Null(_post.Laatste);

        _klok.Advance(Wachtwoordherstel.PauzeTussenMails);
        await Dienst(db).VraagAanAsync(gebruiker.Email, "https://wattzicht.nl", "nl");
        Assert.NotNull(_post.Laatste);
        Assert.NotEqual(eerste, _post.Laatste!.Value.Tekst);
    }

    [Fact]
    public async Task De_mail_wijst_naar_de_site_en_volgt_de_taal()
    {
        await using var db = Db();
        var gebruiker = await NieuweGebruiker(db);

        await Dienst(db).VraagAanAsync(gebruiker.Email, "https://wattzicht.nl", "tr");

        Assert.Contains("sıfırlayın", _post.Laatste!.Value.Onderwerp);
        Assert.Contains("https://wattzicht.nl/wachtwoord-herstellen?token=", _post.Laatste!.Value.Tekst);
    }

    /// <summary>
    /// Wie een mail van ons kon openen heeft bewezen dat het postvak van hem is. Dat is precies
    /// wat de bevestiging vraagt, dus die hoort hierna niet meer open te staan.
    /// </summary>
    [Fact]
    public async Task Herstellen_bevestigt_meteen_het_adres()
    {
        await using var db = Db();
        var gebruiker = await NieuweGebruiker(db);
        Assert.Null(gebruiker.EmailVerifiedAt);

        await Dienst(db).VraagAanAsync(gebruiker.Email, "https://wattzicht.nl", "nl");
        await Dienst(db).HerstelAsync(Sleutel(), "nieuwgeheim123");

        Assert.NotNull((await db.Users.FirstAsync(u => u.Id == gebruiker.Id)).EmailVerifiedAt);
    }

    // ---- Hulp ------------------------------------------------------------

    private string Sleutel()
    {
        var tekst = _post.Laatste!.Value.Tekst;
        var begin = tekst.IndexOf("token=", StringComparison.Ordinal) + "token=".Length;
        var eind = tekst.IndexOfAny([' ', '\n', '\r'], begin);
        return eind < 0 ? tekst[begin..] : tekst[begin..eind];
    }

    private async Task<User> NieuweGebruiker(AppDbContext db, string email = "bewoner@voorbeeld.nl")
    {
        var woning = new Household
        {
            Id = Guid.NewGuid(),
            Name = "Thuis",
            InstallerId = Installateur,
            CreatedAt = Nu,
        };
        var gebruiker = new User
        {
            Id = Guid.NewGuid(),
            Email = email,
            PasswordHash = _hasher.Hash("oudgeheim123"),
            Role = UserRole.Resident,
            HouseholdId = woning.Id,
            InstallerId = Installateur,
            CreatedAt = Nu,
        };
        db.Households.Add(woning);
        db.Users.Add(gebruiker);
        await db.SaveChangesAsync();
        return gebruiker;
    }

    private AppDbContext Db() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_dbNaam).Options, TenantContext.System);

    private Wachtwoordherstel Dienst(AppDbContext db) =>
        new(db, _post, _hasher, _klok, NullLogger<Wachtwoordherstel>.Instance);

    /// <summary>Een postvak dat niets verstuurt maar onthoudt wat eruit gegaan zou zijn.</summary>
    private sealed class PostVak : IMailVerzender
    {
        public bool Ingesteld => true;

        public (string Naar, string Onderwerp, string Tekst)? Laatste { get; private set; }

        public void Wis() => Laatste = null;

        public Task<string?> VerstuurAsync(string naar, string onderwerp, string tekst, CancellationToken ct = default)
        {
            Laatste = (naar, onderwerp, tekst);
            return Task.FromResult<string?>(null);
        }
    }
}
