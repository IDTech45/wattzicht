using Microsoft.EntityFrameworkCore;
using Wattzicht.Api.Connectors;
using Wattzicht.Api.Data;
using Wattzicht.Shared;

namespace Wattzicht.Api.Services;

/// <summary>
/// Eén blok bovenaan het beheerpaneel met alles wat vanzelf hoort te draaien: de achtergrondtaken,
/// de koppelingen per merk, en de post.
///
/// Overgenomen uit LaadCash, en om dezelfde reden: daar heeft de sync weken stilgelegen zonder dat
/// iemand het zag. Fouten komen in het logboek, maar stilte niet, en stilte is wat een omgevallen
/// achtergrondtaak je te zien geeft. Bij Wattzicht is dat erger dan bij LaadCash: een gemiste ronde
/// is een gat in iemands grafiek, en dat gat komt niet meer terug.
///
/// Vandaar de drie kleuren met een vaste betekenis. Groen draait zoals het hoort, oranje vraagt
/// aandacht maar houdt niets tegen, rood betekent dat er nu geen data binnenkomt. Zou oranje ook
/// "misschien ooit een probleem" gaan betekenen, dan kijkt niemand er meer naar.
/// </summary>
public sealed class Systeemstatus(
    AppDbContext db,
    Hartslag hartslag,
    Taakhartslag taken,
    ConnectorRegistry registry,
    IMailVerzender mail,
    IPushSender push,
    TimeProvider clock)
{
    private const string Ok = "ok";
    private const string Opletten = "warn";
    private const string Storing = "bad";
    private const string Onbekend = "unknown";

    /// <summary>
    /// Een apparaat dat een etmaal niets leverde noemen we stil. Ruim gekozen: een bewoner die zijn
    /// router een avond uitzet hoeft geen storing op te leveren.
    /// </summary>
    private static readonly TimeSpan StilNa = TimeSpan.FromHours(24);

    /// <summary>Zo lang mag de uitleesronde zwijgen. Hij draait elke vijf minuten.</summary>
    private static readonly TimeSpan RondeMaxStilte = TimeSpan.FromMinutes(30);

    public async Task<SysteemstatusDto> LeesAsync(CancellationToken ct = default)
    {
        var nu = clock.GetUtcNow();
        var rijen = new List<StatusRegelDto> { Uitleesronde() };

        rijen.AddRange(Achtergrondtaken.Alle.Select(t => Taak(t, nu)));
        rijen.AddRange(await KoppelingenAsync(nu, ct));
        rijen.AddRange(await PostAsync(nu, ct));

        // De slechtste rij bepaalt de kleur van het hele blok. Eén rode koppeling tussen tien groene
        // rijen is nog steeds een klant zonder data.
        var geheel = rijen.Any(r => r.Staat == Storing) ? Storing
            : rijen.Any(r => r.Staat is Opletten or Onbekend) ? Opletten
            : Ok;

        return new SysteemstatusDto(geheel, nu, rijen);
    }

    /// <summary>
    /// De uitleesronde staat apart, want die heeft zijn eigen hartslag met tellers erin. Hoeveel
    /// apparaten de laatste ronde haalde zegt meer dan of hij gedraaid heeft.
    /// </summary>
    private StatusRegelDto Uitleesronde()
    {
        const string wat = "Leest elke vijf minuten alle gekoppelde apparaten uit.";
        var stand = hartslag.Stand();
        var stilte = stand.Stilte;

        // Nog geen ronde sinds de start. Dat is even normaal, maar niet een half uur later.
        if (stand.LaatsteRonde is null)
        {
            return new StatusRegelDto("ronde", "Uitleesronde", "Achtergrondtaken",
                stilte > RondeMaxStilte ? Storing : Onbekend,
                stilte > RondeMaxStilte
                    ? $"sinds het starten geen enkele ronde afgerond, al {Geleden(stilte)}"
                    : "nog geen ronde sinds het starten",
                null, wat);
        }

        if (stilte > RondeMaxStilte)
        {
            return new StatusRegelDto("ronde", "Uitleesronde", "Achtergrondtaken", Storing,
                $"staat stil, laatste ronde {Geleden(stilte)}", stand.LaatsteRonde, wat);
        }

        var mislukt = stand.ApparatenMislukt;
        var detail = $"{Geleden(stilte)} gedraaid, {stand.Huishoudens} woningen, "
            + $"{stand.ApparatenOk} apparaten gelukt"
            + (mislukt > 0 ? $", {mislukt} mislukt" : string.Empty);

        return new StatusRegelDto("ronde", "Uitleesronde", "Achtergrondtaken",
            mislukt > 0 ? Opletten : Ok, detail, stand.LaatsteRonde, wat);
    }

    private StatusRegelDto Taak(Achtergrondtaak taak, DateTimeOffset nu)
    {
        var stand = taken.Stand(taak.Sleutel);

        // Nog nooit gepingd. Dat hoort niet, maar het is ook geen bewijs van een storing: na een
        // herstart is de hartslag leeg tot de eerste ronde klaar is.
        if (stand is null)
        {
            return new StatusRegelDto(taak.Sleutel, taak.Label, "Achtergrondtaken", Onbekend,
                "nog niet gedraaid sinds de laatste herstart", null, taak.Wat);
        }

        if (!stand.Value.Gelukt)
        {
            return new StatusRegelDto(taak.Sleutel, taak.Label, "Achtergrondtaken", Storing,
                "laatste ronde mislukt: " + Kort(stand.Value.Detail), stand.Value.LaatsteRonde, taak.Wat);
        }

        var stilte = nu - stand.Value.LaatsteRonde;
        if (stilte > taak.MaxStilte)
        {
            return new StatusRegelDto(taak.Sleutel, taak.Label, "Achtergrondtaken", Storing,
                $"staat stil, laatste ronde {Geleden(stilte)}", stand.Value.LaatsteRonde, taak.Wat);
        }

        return new StatusRegelDto(taak.Sleutel, taak.Label, "Achtergrondtaken", Ok,
            $"gedraaid {Geleden(stilte)}", stand.Value.LaatsteRonde, taak.Wat);
    }

    /// <summary>
    /// Eén rij per merk. Niet per apparaat: met vijftig woningen wordt dat een lijst waar je
    /// overheen kijkt, en wat je wil weten is of een hele koppeling eruit ligt.
    /// </summary>
    private async Task<List<StatusRegelDto>> KoppelingenAsync(DateTimeOffset nu, CancellationToken ct)
    {
        var grens = nu - StilNa;
        var merken = await db.Devices.IgnoreQueryFilters()
            .GroupBy(d => d.Brand)
            .Select(g => new
            {
                Merk = g.Key,
                Aantal = g.Count(),
                MetFout = g.Count(d => d.LastError != null),
                Stil = g.Count(d => d.LastSeenAt == null || d.LastSeenAt < grens),
                Laatste = g.Max(d => d.LastSeenAt),
            })
            .ToListAsync(ct);

        var rijen = new List<StatusRegelDto>();
        foreach (var m in merken.OrderByDescending(m => m.Aantal))
        {
            var naam = m.Merk.ToString();

            // Een merk dat wij niet kunnen uitlezen is geen storing van ons. Zulke apparaten leveren
            // via een bestand of helemaal niet, en dat is werk bij de klant. Bij LaadCash kleurde
            // precies dit geval de hele balk rood voor iets wat nooit opgelost gaat worden.
            if (!registry.IsSupported(m.Merk))
            {
                rijen.Add(new StatusRegelDto("merk:" + naam, naam, "Koppelingen", Opletten,
                    $"{Apparaten(m.Aantal)}, maar dit merk kunnen wij niet automatisch uitlezen",
                    m.Laatste, "Deze apparaten leveren alleen via een bestand of via de app."));
                continue;
            }

            var staat = m.MetFout == m.Aantal || m.Stil == m.Aantal ? Storing
                : m.MetFout > 0 || m.Stil > 0 ? Opletten
                : Ok;

            var detail = Apparaten(m.Aantal);
            if (m.MetFout > 0) detail += $", {m.MetFout} met een foutmelding";
            if (m.Stil > 0) detail += $", {m.Stil} langer dan een dag stil";
            if (m.MetFout == 0 && m.Stil == 0) detail += ", alles levert data";

            rijen.Add(new StatusRegelDto("merk:" + naam, naam, "Koppelingen", staat, detail, m.Laatste,
                "Apparaten van dit merk die wij automatisch uitlezen."));
        }

        if (rijen.Count == 0)
        {
            rijen.Add(new StatusRegelDto("merk:geen", "Nog geen apparaten", "Koppelingen", Onbekend,
                "er is nog niets gekoppeld", null,
                "Zodra er een apparaat gekoppeld is, staat het merk hier."));
        }

        return rijen;
    }

    private async Task<List<StatusRegelDto>> PostAsync(DateTimeOffset nu, CancellationToken ct)
    {
        // Mail is rood en niet oranje als hij niet staat: zonder mail komt niemand voorbij het
        // bevestigen van zijn adres, dus dan kan er niemand meer aanmelden.
        var rijen = new List<StatusRegelDto>
        {
            new("mail", "E-mail", "Post en meldingen",
                mail.Ingesteld ? Ok : Storing,
                mail.Ingesteld ? "verzender staat ingesteld" : "geen mailserver ingesteld, er gaat niets de deur uit",
                null, "Bevestigingsmails, wachtwoord vergeten en het maandbericht."),

            new("push", "Pushmeldingen", "Post en meldingen",
                push.Enabled ? Ok : Opletten,
                push.Enabled ? "sleutel staat ingesteld" : "geen sleutel, de app krijgt geen meldingen",
                null, "Meldingen naar de telefoon over laadmomenten en storingen."),
        };

        var openMeldingen = await db.Alerts.IgnoreQueryFilters().CountAsync(a => a.ResolvedAt == null, ct);
        rijen.Add(new StatusRegelDto("meldingen", "Openstaande meldingen", "Post en meldingen",
            openMeldingen > 0 ? Opletten : Ok,
            openMeldingen > 0 ? $"{openMeldingen} nog niet opgelost" : "geen openstaande meldingen",
            null, "Storingen bij bewoners die nog niet verholpen zijn."));

        var onleesbaar = await db.FailedImports.IgnoreQueryFilters().CountAsync(ct);
        if (onleesbaar > 0)
        {
            rijen.Add(new StatusRegelDto("onleesbaar", "Niet gelezen documenten", "Post en meldingen", Opletten,
                $"{onleesbaar} document(en) die wij niet konden lezen", null,
                "Uploads waar geen meterstanden uit kwamen."));
        }

        // Onbevestigde adressen. Een paar is normaal, een stapel betekent bijna altijd een bot: in
        // november waren 139 van de 145 woningen op die manier binnengekomen.
        var onbevestigd = await db.Users.IgnoreQueryFilters()
            .CountAsync(u => u.EmailVerifiedAt == null && u.CreatedAt > nu.AddDays(-7), ct);
        rijen.Add(new StatusRegelDto("onbevestigd", "Onbevestigde adressen", "Post en meldingen",
            onbevestigd >= BotGrens ? Opletten : Ok,
            onbevestigd == 0
                ? "iedereen van deze week heeft zijn adres bevestigd"
                : $"{onbevestigd} van deze week nog niet bevestigd",
            null, "Accounts die hun adres nooit bevestigden. Een stapel wijst op een bot."));

        return rijen;
    }

    /// <summary>Vanaf hoeveel onbevestigde adressen in een week dit aandacht vraagt.</summary>
    private const int BotGrens = 10;

    private static string Apparaten(int n) => n == 1 ? "één apparaat" : $"{n} apparaten";

    private static string Kort(string? tekst) =>
        string.IsNullOrWhiteSpace(tekst) ? "onbekende fout"
        : tekst.Length <= 120 ? tekst
        : tekst[..117] + "…";

    private static string Geleden(TimeSpan verstreken)
    {
        if (verstreken < TimeSpan.FromMinutes(2)) return "zojuist";
        if (verstreken < TimeSpan.FromHours(1)) return $"{(int)verstreken.TotalMinutes} min geleden";
        if (verstreken < TimeSpan.FromDays(2)) return $"{(int)verstreken.TotalHours} uur geleden";
        return $"{(int)verstreken.TotalDays} dagen geleden";
    }
}
