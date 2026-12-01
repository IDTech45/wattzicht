using Xunit;

namespace Wattzicht.Api.Tests;

/// <summary>
/// Dat de aanmeldmelding ook echt aan het aanmelden hangt.
///
/// <see cref="AanmeldMeldingTests"/> toetst wat er in het bericht staat, maar niet of iemand het
/// ooit aanroept. Juist dat is wat hier misging: bij LaadCash kwam zo'n melding altijd al binnen en
/// bij Wattzicht niet, en daardoor viel pas bij het openen van de database op dat 139 van de 145
/// woningen door een bot waren aangemaakt. Een melding die nergens aan hangt levert precies
/// diezelfde blinde vlek op, en dan lijkt het nog opgelost ook.
///
/// Er zijn twee wegen waarlangs een account ontstaat: het formulier en doorgaan met Google of
/// Apple. Beide staan hieronder, want de tweede is makkelijk te vergeten.
/// </summary>
[Trait("LeestBronbestanden", "ja")]
public sealed class AanmeldMeldingAangeslotenTests
{
    private static string Lees(params string[] pad)
    {
        var hier = new DirectoryInfo(AppContext.BaseDirectory);
        while (hier is not null && !File.Exists(Path.Combine(hier.FullName, "Wattzicht.sln")))
            hier = hier.Parent;
        Assert.NotNull(hier);
        return File.ReadAllText(Path.Combine(new[] { hier!.FullName }.Concat(pad).ToArray()));
    }

    [Fact]
    public void Allebei_de_aanmeldroutes_melden_het()
    {
        var bron = Lees("src", "Wattzicht.Api", "Endpoints", "AuthEndpoints.cs");

        var formulier = bron[bron.IndexOf("RegisterAsync(", StringComparison.Ordinal)..];
        var extern_ = formulier.IndexOf("ExternalAsync(", StringComparison.Ordinal);
        Assert.True(extern_ > 0, "ExternalAsync hoort na RegisterAsync te staan.");

        Assert.Contains("aanmeldmelding.MeldAsync(", formulier[..extern_], StringComparison.Ordinal);
        Assert.Contains("aanmeldmelding.MeldAsync(", formulier[extern_..], StringComparison.Ordinal);
    }

    [Fact]
    public void De_dienst_staat_geregistreerd()
    {
        // Zonder registratie start de API niet eens, maar dan is het een storing bij het deployen in
        // plaats van iets wat een test tegenhoudt.
        Assert.Contains("IAanmeldMelding, AanmeldMelding", Lees("src", "Wattzicht.Api", "Program.cs"),
            StringComparison.Ordinal);
    }
}
