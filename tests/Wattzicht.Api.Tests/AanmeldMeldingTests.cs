using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Wattzicht.Api.Data;
using Wattzicht.Api.Services;

namespace Wattzicht.Api.Tests;

/// <summary>
/// De melding naar de beheerder bij een nieuwe aanmelding.
///
/// Dit bestond bij LaadCash al en bij Wattzicht niet, en dat is te merken geweest: dat 139 van de
/// 145 woningen door een bot waren aangemaakt bleek pas toen iemand de database opende. Wat hier
/// vastligt is dat de melding de twee dingen bevat waarmee je dat ziet (wie en waarlangs), dat het
/// nog-niet-bevestigd erbij staat, en dat een mislukte melding de aanmelding niet omver trekt.
/// </summary>
public sealed class AanmeldMeldingTests
{
    [Fact]
    public async Task De_melding_noemt_wie_zich_aanmeldde_en_waarlangs()
    {
        var post = new PostVak();
        await Dienst(post).MeldAsync(Gebruiker(), Woning(), Installateur(), "de code van Triple Energie");

        var mail = Assert.Single(post.Verstuurd);
        Assert.Contains("gulay@example.com", mail.Onderwerp);
        Assert.Contains("gulay@example.com", mail.Tekst);
        Assert.Contains("Enschede", mail.Tekst);
        Assert.Contains("de code van Triple Energie", mail.Tekst);
        Assert.Contains("Triple Energie", mail.Tekst);
    }

    [Fact]
    public async Task Er_staat_bij_dat_het_adres_nog_niet_bevestigd_is()
    {
        // Zonder dit leest elke melding als een nieuwe klant, ook de bot-aanmeldingen die na zeven
        // dagen weer verdwijnen.
        var post = new PostVak();
        await Dienst(post).MeldAsync(Gebruiker(), Woning(), Installateur(), "het aanmeldformulier");

        Assert.Contains("nog niet bevestigd", Assert.Single(post.Verstuurd).Tekst);
    }

    [Fact]
    public async Task De_systeeminstallateur_wordt_niet_als_installateur_genoemd()
    {
        // Dat is onze eigen standaardwaarde voor wie zonder code binnenkomt, geen partner.
        var post = new PostVak();
        var systeem = new Installer { Id = SysteemInstallateur.Id, Name = "Wattzicht" };

        await Dienst(post).MeldAsync(Gebruiker(), Woning(), systeem, "het aanmeldformulier");

        Assert.DoesNotContain("Installateur:", Assert.Single(post.Verstuurd).Tekst);
    }

    [Fact]
    public async Task Meerdere_adressen_krijgen_allemaal_een_bericht()
    {
        // De mailverzender neemt één ontvanger per bericht, dus moet de melder zelf splitsen.
        var post = new PostVak();
        await Dienst(post, "ibo.dogan45@gmail.com, info@wattzicht.nl")
            .MeldAsync(Gebruiker(), Woning(), Installateur(), "het aanmeldformulier");

        Assert.Equal(["ibo.dogan45@gmail.com", "info@wattzicht.nl"], post.Verstuurd.Select(m => m.Naar));
    }

    [Fact]
    public async Task Een_mislukte_melding_laat_de_aanmelding_staan()
    {
        // Het account bestaat al als wij dit versturen. Een kapotte mailserver mag geen mislukte
        // aanmelding opleveren.
        await Dienst(new StukkePost()).MeldAsync(Gebruiker(), Woning(), Installateur(), "het aanmeldformulier");
    }

    private static AanmeldMelding Dienst(IMailVerzender post, string? beheerder = null)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mail:Beheerder"] = beheerder ?? "ibo.dogan45@gmail.com",
            })
            .Build();

        return new AanmeldMelding(post, config, NullLogger<AanmeldMelding>.Instance);
    }

    private static User Gebruiker() => new() { Id = Guid.NewGuid(), Email = "gulay@example.com" };

    private static Household Woning() => new() { Id = Guid.NewGuid(), Name = "Thuis", City = "Enschede", Plan = "installer" };

    private static Installer Installateur() => new() { Id = Guid.NewGuid(), Name = "Triple Energie" };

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
