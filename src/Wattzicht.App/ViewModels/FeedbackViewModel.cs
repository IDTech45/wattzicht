using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wattzicht.App.Services;
using Wattzicht.Shared;

namespace Wattzicht.App.ViewModels;

/// <summary>
/// Het scherm waar iemand kwijt kan wat er beter kan.
///
/// Bewust geen sterrenoordeel. Vier sterren vertellen je niet wat je moet veranderen, en een app
/// die om een cijfer vraagt krijgt een cijfer en verder niets. Hier staat één open vraag met vier
/// soorten ervoor, zodat de inbox te sorteren is zonder dat de schrijver een formulier invult.
///
/// Scherm, versie en platform stuurt de app zelf mee. Dat scheelt de bewoner uitleg en is precies
/// het verschil tussen een opmerking waar je iets mee kunt en "de grafiek klopt niet".
/// </summary>
public sealed partial class FeedbackViewModel(ApiClient api, AuthService auth) : BaseViewModel
{
    /// <summary>Korter dan dit is geen opmerking maar een misklik. Gelijk aan de grens op de server.</summary>
    private const int MinTekst = 3;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KanVersturen))]
    private string _tekst = string.Empty;

    /// <summary>0 = kan beter, 1 = klopt niet, 2 = mis ik, 3 = bevalt juist. Zie <see cref="FeedbackSoort"/>.</summary>
    [ObservableProperty]
    private int _soort;

    [ObservableProperty]
    private bool _wilAntwoord = true;

    /// <summary>Staat er na het versturen; het formulier maakt dan plaats voor een bedankje.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NogNietVerstuurd))]
    private bool _verstuurd;

    /// <summary>
    /// Waar de gebruiker vandaan kwam. Wordt gezet door wie dit scherm opent, zodat een opmerking
    /// vanaf het dashboard niet als "feedback" binnenkomt maar als "feedback op vandaag".
    /// </summary>
    public string? Scherm { get; set; }

    public bool NogNietVerstuurd => !Verstuurd;

    public bool KanVersturen => Tekst.Trim().Length >= MinTekst;

    public string Titel => Taal.T("feedback.titel");
    public string Uitleg => Taal.T("feedback.uitleg");
    public string SoortLabel => Taal.T("feedback.soort");
    public string TekstLabel => Taal.T("feedback.tekst");
    public string TekstPlaats => Taal.T("feedback.tekst-plaats");
    public string WilAntwoordLabel => Taal.T("feedback.wil-antwoord");
    public string WilAntwoordUitleg => Taal.T("feedback.wil-antwoord-uitleg");
    public string VersturenLabel => Taal.T("feedback.versturen");
    public string DankTekst => Taal.T("feedback.verstuurd");

    public IReadOnlyList<string> Soorten =>
    [
        Taal.T("feedback.soort.beter"),
        Taal.T("feedback.soort.fout"),
        Taal.T("feedback.soort.idee"),
        Taal.T("feedback.soort.goed"),
    ];

    [RelayCommand]
    private async Task VerstuurAsync()
    {
        if (!KanVersturen)
        {
            ErrorMessage = Taal.T("feedback.te-kort");
            return;
        }

        await RunSafeAsync(async () =>
        {
            await api.FeedbackAsync(new FeedbackRequest(
                (FeedbackSoort)Soort,
                Tekst.Trim(),
                Scherm,
                AppConfig.Version,
                Platform(),
                WilAntwoord));

            Verstuurd = true;

            // De vraag is nu beantwoord, dus hij hoeft niet meer gesteld te worden. Ook als dit
            // scherm via het menu geopend werd: wie uit zichzelf schrijft heeft geen duwtje nodig.
            FeedbackVraag.Beantwoord();
        }, auth);

        // Ging er iets mis zonder dat de server een reden gaf (geen netwerk, bijvoorbeeld), dan
        // staat er niets op het scherm en lijkt het verstuurd. Dat is de ergste uitkomst: dan denkt
        // iemand dat hij het gezegd heeft terwijl het nergens aankwam.
        if (!Verstuurd && !HasError) ErrorMessage = Taal.T("feedback.mislukt");
    }

    private static string Platform() => DeviceInfo.Current.Platform == DevicePlatform.iOS ? "ios" : "android";
}
