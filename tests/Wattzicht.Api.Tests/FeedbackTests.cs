using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Wattzicht.Api.Data;
using Wattzicht.Api.Services;
using Wattzicht.Shared;

namespace Wattzicht.Api.Tests;

/// <summary>
/// Feedback: wat er in de melding staat, en wanneer de afzender bericht krijgt.
///
/// Dat tweede is waar dit hele ding om draait. Feedback die in een put valt krijg je één keer: wie
/// nooit iets terughoort schrijft het volgende niet meer op. Daarom legt deze test vooral vast
/// wanneer er wél en wanneer er géén bericht uitgaat. Een mail zonder nieuws is net zo schadelijk
/// als helemaal geen mail, want daarna gaat ook de mail die er wel toe doet ongelezen weg.
/// </summary>
public sealed class FeedbackTests
{
    private static readonly DateTimeOffset Nu = new(2026, 12, 1, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void De_melding_bevat_het_scherm_en_de_versie()
    {
        // Zonder die twee is de helft van de feedback niet na te lopen: "de grafiek klopt niet" is
        // onbruikbaar als je niet weet welke grafiek en welke versie.
        var tekst = FeedbackMelding.Beheerderstekst(Punt(scherm: "vandaag", versie: "1.0.9"));

        Assert.Contains("vandaag", tekst);
        Assert.Contains("1.0.9", tekst);
        Assert.Contains("staat de batterij er niet bij", tekst);
    }

    [Fact]
    public void De_melding_zegt_of_iemand_antwoord_wil()
    {
        Assert.Contains("wil hij niet", FeedbackMelding.Beheerderstekst(Punt()));
        Assert.Contains("gulay@example.com",
            FeedbackMelding.Beheerderstekst(Punt(email: "gulay@example.com")));
    }

    [Fact]
    public async Task Wie_antwoord_wilde_hoort_het_als_zijn_punt_is_opgepakt()
    {
        var post = new PostVak();
        var punt = Punt(email: "gulay@example.com");
        punt.Status = FeedbackStatus.Opgepakt;

        Assert.True(await Dienst(post).KoppelTerugAsync(punt));

        var mail = Assert.Single(post.Verstuurd);
        Assert.Equal("gulay@example.com", mail.Naar);
        // Zijn eigen tekst hoort erin: na drie weken weet hij niet meer wat hij schreef.
        Assert.Contains("staat de batterij er niet bij", mail.Tekst);
    }

    [Fact]
    public async Task Bij_nieuw_gaat_er_geen_bericht_uit()
    {
        // "We hebben je bericht ontvangen" is geen nieuws. Dat leert mensen af om de volgende mail
        // open te maken, en dan mist ook het bericht dat er wel toe doet.
        var post = new PostVak();
        var punt = Punt(email: "gulay@example.com");
        punt.Status = FeedbackStatus.Nieuw;

        Assert.False(await Dienst(post).KoppelTerugAsync(punt));
        Assert.Empty(post.Verstuurd);
    }

    [Fact]
    public async Task Wie_geen_antwoord_wilde_krijgt_niets()
    {
        var post = new PostVak();
        var punt = Punt();
        punt.Status = FeedbackStatus.Gedaan;

        Assert.False(await Dienst(post).KoppelTerugAsync(punt));
        Assert.Empty(post.Verstuurd);
    }

    [Fact]
    public async Task Ook_een_nee_wordt_teruggekoppeld()
    {
        // Juist dit. Horen dat het niet doorgaat is vervelender dan niets horen, maar niets horen is
        // wat mensen laat stoppen met schrijven.
        var post = new PostVak();
        var punt = Punt(email: "gulay@example.com");
        punt.Status = FeedbackStatus.NietGedaan;

        Assert.True(await Dienst(post).KoppelTerugAsync(punt));
        Assert.Single(post.Verstuurd);
    }

    [Theory]
    [InlineData("nl")]
    [InlineData("en")]
    [InlineData("tr")]
    public async Task Het_bericht_komt_in_de_taal_waarin_hij_schreef(string taal)
    {
        var post = new PostVak();
        var punt = Punt(email: "gulay@example.com");
        punt.Status = FeedbackStatus.Gedaan;
        punt.Taal = taal;

        Assert.True(await Dienst(post).KoppelTerugAsync(punt));

        var mail = Assert.Single(post.Verstuurd);
        Assert.Equal(Wattzicht.Shared.Taal.Teksten.T(taal, "mail.feedback.gedaan.onderwerp"), mail.Onderwerp);
    }

    [Fact]
    public async Task Een_stukke_mailserver_telt_niet_als_teruggekoppeld()
    {
        // Anders staat er "bericht gestuurd" bij iemand die nooit iets kreeg, en dat is erger dan
        // niets sturen: dan weet je niet eens dat je het nog moet doen.
        var punt = Punt(email: "gulay@example.com");
        punt.Status = FeedbackStatus.Gedaan;

        Assert.False(await Dienst(new StukkePost()).KoppelTerugAsync(punt));
    }

    [Fact]
    public async Task Een_mislukte_melding_laat_de_opmerking_staan()
    {
        // Op het moment dat wij melden, staat de opmerking al in de database.
        await Dienst(new StukkePost()).MeldAsync(Punt());
    }

    private static FeedbackMelding Dienst(IMailVerzender post)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Mail:Beheerder"] = "ibo.dogan45@gmail.com" })
            .Build();

        return new FeedbackMelding(post, config, NullLogger<FeedbackMelding>.Instance);
    }

    private static Feedback Punt(string? scherm = null, string? versie = null, string? email = null) => new()
    {
        Id = Guid.NewGuid(),
        Soort = FeedbackSoort.Beter,
        Tekst = "Op het scherm van vandaag staat de batterij er niet bij.",
        Scherm = scherm,
        AppVersie = versie,
        Platform = "android",
        Taal = "nl",
        Email = email,
        CreatedAt = Nu,
    };

    private sealed class PostVak : IMailVerzender
    {
        public bool Ingesteld => true;

        public List<(string Naar, string Onderwerp, string Tekst)> Verstuurd { get; } = [];

        public Task<string?> VerstuurAsync(string naar, string onderwerp, string tekst, CancellationToken ct = default)
        {
            Verstuurd.Add((naar, onderwerp, tekst));
            return Task.FromResult<string?>(null);
        }
    }

    private sealed class StukkePost : IMailVerzender
    {
        public bool Ingesteld => true;

        public Task<string?> VerstuurAsync(string naar, string onderwerp, string tekst, CancellationToken ct = default)
            => throw new InvalidOperationException("mailserver onbereikbaar");
    }
}
