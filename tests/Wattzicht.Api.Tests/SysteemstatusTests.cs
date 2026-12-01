using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Wattzicht.Api.Connectors;
using Wattzicht.Api.Data;
using Wattzicht.Api.Services;
using Wattzicht.Shared;

namespace Wattzicht.Api.Tests;

/// <summary>
/// De systeemstatus bovenaan het beheerpaneel.
///
/// Dit blok bestaat omdat stilte zich nooit meldt. Een achtergrondtaak die omvalt geeft geen fout,
/// hij houdt gewoon op, en bij Wattzicht is dat een gat in iemands grafiek dat niet meer terugkomt.
/// Wat hier vastligt is dus vooral dat de drie kleuren betekenen wat ze zeggen: een taak die stil
/// staat moet rood worden, en iets waar wij niets aan kunnen doen mag nooit rood worden. Zodra
/// oranje "misschien ooit een probleem" gaat betekenen, kijkt niemand er meer naar.
/// </summary>
public sealed class SysteemstatusTests
{
    private static readonly DateTimeOffset Nu = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly string _dbNaam = Guid.NewGuid().ToString();
    private readonly FakeTimeProvider _klok = new(Nu);

    [Fact]
    public async Task Een_taak_die_stilstaat_wordt_rood()
    {
        var taken = new Taakhartslag(_klok);
        taken.Klaar("weer");

        // De weerverwachting mag 14 uur zwijgen. Twee dagen is dus geen late ronde meer.
        _klok.Advance(TimeSpan.FromDays(2));

        var rij = (await Lees(taken)).Rijen.Single(r => r.Sleutel == "weer");
        Assert.Equal("bad", rij.Staat);
        Assert.Contains("staat stil", rij.Detail);
    }

    [Fact]
    public async Task Een_taak_die_net_gedraaid_heeft_is_groen()
    {
        var taken = new Taakhartslag(_klok);
        taken.Klaar("weer");

        var rij = (await Lees(taken)).Rijen.Single(r => r.Sleutel == "weer");
        Assert.Equal("ok", rij.Staat);
    }

    [Fact]
    public async Task Een_mislukte_ronde_is_rood_met_de_fout_erbij()
    {
        var taken = new Taakhartslag(_klok);
        taken.Mislukt("maandbericht", "SMTP weigerde de verbinding");

        var rij = (await Lees(taken)).Rijen.Single(r => r.Sleutel == "maandbericht");
        Assert.Equal("bad", rij.Staat);
        Assert.Contains("SMTP weigerde de verbinding", rij.Detail);
    }

    [Fact]
    public async Task Elke_vastgelegde_taak_staat_in_de_lijst_ook_als_hij_nooit_pingde()
    {
        // Dit is het hele punt. Een taak die niet opstart pingt ook niet, en als hij dan uit de
        // lijst verdwijnt zie je precies het geval niet dat je wilde zien.
        var status = await Lees(new Taakhartslag(_klok));

        foreach (var taak in Achtergrondtaken.Alle)
        {
            var rij = status.Rijen.Single(r => r.Sleutel == taak.Sleutel);
            Assert.Equal("unknown", rij.Staat);
            Assert.Contains("nog niet gedraaid", rij.Detail);
        }
    }

    [Fact]
    public async Task Een_merk_dat_wij_niet_kunnen_uitlezen_wordt_niet_rood()
    {
        // Zo'n apparaat levert via een bestand of via de app. Dat is werk bij de klant, geen storing
        // bij ons. Bij LaadCash kleurde precies dit geval de hele balk rood voor iets wat nooit
        // opgelost gaat worden.
        await using var db = Db();
        await ZetApparaat(db, DeviceBrand.Growatt, laatstGezien: null);

        var rij = (await Lees(new Taakhartslag(_klok), db)).Rijen.Single(r => r.Sleutel == "merk:Growatt");
        Assert.Equal("warn", rij.Staat);
        Assert.Contains("niet automatisch uitlezen", rij.Detail);
    }

    [Fact]
    public async Task Een_koppeling_die_een_dag_niets_leverde_is_rood()
    {
        await using var db = Db();
        await ZetApparaat(db, DeviceBrand.Enphase, laatstGezien: Nu.AddDays(-3));

        var rij = (await Lees(new Taakhartslag(_klok), db)).Rijen.Single(r => r.Sleutel == "merk:Enphase");
        Assert.Equal("bad", rij.Staat);
        Assert.Contains("langer dan een dag stil", rij.Detail);
    }

    [Fact]
    public async Task Een_koppeling_die_gewoon_levert_is_groen()
    {
        await using var db = Db();
        await ZetApparaat(db, DeviceBrand.Enphase, laatstGezien: Nu.AddMinutes(-10));

        var rij = (await Lees(new Taakhartslag(_klok), db)).Rijen.Single(r => r.Sleutel == "merk:Enphase");
        Assert.Equal("ok", rij.Staat);
    }

    [Fact]
    public async Task Zonder_mailserver_is_het_blok_rood()
    {
        // Zonder mail komt niemand voorbij het bevestigen van zijn adres, dus kan er niemand meer
        // aanmelden. Dat is geen aandachtspunt, dat is stil liggen.
        var status = await Lees(new Taakhartslag(_klok), mailIngesteld: false);

        Assert.Equal("bad", status.Rijen.Single(r => r.Sleutel == "mail").Staat);
        Assert.Equal("bad", status.Geheel);
    }

    [Fact]
    public async Task Een_stapel_onbevestigde_adressen_valt_op()
    {
        // In november kwamen 139 van de 145 woningen van een bot. Dat hoort hier zichtbaar te zijn
        // zonder dat iemand de database opent.
        await using var db = Db();
        for (var i = 0; i < 12; i++)
        {
            db.Users.Add(new User { Id = Guid.NewGuid(), Email = $"bot{i}@example.com", CreatedAt = Nu.AddHours(-1) });
        }
        await db.SaveChangesAsync();

        var rij = (await Lees(new Taakhartslag(_klok), db)).Rijen.Single(r => r.Sleutel == "onbevestigd");
        Assert.Equal("warn", rij.Staat);
        Assert.Contains("12", rij.Detail);
    }

    [Fact]
    public async Task Een_bevestigd_adres_telt_niet_mee_als_onbevestigd()
    {
        await using var db = Db();
        db.Users.Add(new User
        {
            Id = Guid.NewGuid(),
            Email = "gulay@example.com",
            CreatedAt = Nu.AddHours(-1),
            EmailVerifiedAt = Nu.AddMinutes(-30),
        });
        await db.SaveChangesAsync();

        var rij = (await Lees(new Taakhartslag(_klok), db)).Rijen.Single(r => r.Sleutel == "onbevestigd");
        Assert.Equal("ok", rij.Staat);
    }

    [Fact]
    public async Task De_slechtste_rij_bepaalt_de_kleur_van_het_blok()
    {
        // Eén rode koppeling tussen tien groene rijen is nog steeds een klant zonder data.
        var taken = new Taakhartslag(_klok);
        foreach (var t in Achtergrondtaken.Alle) taken.Klaar(t.Sleutel);
        taken.Mislukt("weer", "netwerk onbereikbaar");

        Assert.Equal("bad", (await Lees(taken)).Geheel);
    }

    private async Task<SysteemstatusDto> Lees(
        Taakhartslag taken, AppDbContext? db = null, bool mailIngesteld = true)
    {
        await using var eigen = db is null ? Db() : null;
        var registry = new ConnectorRegistry([new NepConnector()]);

        return await new Systeemstatus(
            db ?? eigen!,
            new Hartslag(_klok),
            taken,
            registry,
            new PostVak(mailIngesteld),
            new StillePush(),
            _klok).LeesAsync();
    }

    private async Task ZetApparaat(AppDbContext db, DeviceBrand merk, DateTimeOffset? laatstGezien)
    {
        var installateur = Guid.NewGuid();
        var woning = Guid.NewGuid();
        db.Installers.Add(new Installer { Id = installateur, Name = "Triple Energie", Slug = "triple", CreatedAt = Nu });
        db.Households.Add(new Household { Id = woning, Name = "Thuis", InstallerId = installateur, CreatedAt = Nu });
        db.Devices.Add(new Device
        {
            Id = Guid.NewGuid(),
            HouseholdId = woning,
            Type = DeviceType.Inverter,
            Brand = merk,
            Name = "Omvormer",
            LastSeenAt = laatstGezien,
        });
        await db.SaveChangesAsync();
    }

    private AppDbContext Db() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_dbNaam).Options, TenantContext.System);

    /// <summary>Eén merk dat wij wel kunnen uitlezen, zodat het verschil met Other te testen is.</summary>
    private sealed class NepConnector : IDeviceConnector
    {
        public DeviceBrand Brand => DeviceBrand.Enphase;

        public Task<ConnectResult> ConnectAsync(ConnectRequest request, CancellationToken ct) =>
            throw new NotSupportedException("deze test leest niets uit");

        public Task<DeviceReading> ReadAsync(Device device, DeviceCredentials credentials, CancellationToken ct) =>
            throw new NotSupportedException("deze test leest niets uit");
    }

    private sealed class PostVak(bool ingesteld) : IMailVerzender
    {
        public bool Ingesteld => ingesteld;

        public Task<string?> VerstuurAsync(string naar, string onderwerp, string tekst, CancellationToken ct = default)
            => Task.FromResult<string?>(null);
    }

    private sealed class StillePush : IPushSender
    {
        public bool Enabled => true;

        public Task<int> SendToHouseholdAsync(Guid householdId, string title, string body,
            string? route = null, CancellationToken ct = default) => Task.FromResult(0);
    }
}
