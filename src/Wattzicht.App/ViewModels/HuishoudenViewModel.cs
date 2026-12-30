using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wattzicht.App.Services;
using Wattzicht.Shared;

namespace Wattzicht.App.ViewModels;

/// <summary>
/// Eén rij in de ledenlijst. Een eigen object met een eigen vlag voor de bevestiging, zodat "weet je het
/// zeker" in de regel zelf kan staan. Een pop-up bevriest op sommige toestellen de rest van het scherm,
/// en bij verwijderen wil je juist zien wie je op het punt staat te verwijderen.
/// </summary>
public sealed partial class LidRij : ObservableObject
{
    public LidRij(HuisgenootDto lid, bool kanVerwijderen)
    {
        UserId = lid.UserId;
        Email = lid.Email;
        KanVerwijderen = kanVerwijderen;
        var badges = new List<string>();
        if (lid.IsEigenaar) badges.Add(Taal.T("huishouden.eigenaar"));
        if (lid.IsJij) badges.Add(Taal.T("huishouden.jij"));
        Badges = string.Join(" · ", badges);
    }

    public Guid UserId { get; }
    public string Email { get; }
    public string Badges { get; }
    public bool HeeftBadges => Badges.Length > 0;
    public bool KanVerwijderen { get; }
    public string ZekerTekst => string.Format(Taal.T("huishouden.verwijder-zeker"), Email);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToonVerwijderKnop))]
    private bool _bevestigen;

    public bool ToonVerwijderKnop => KanVerwijderen && !Bevestigen;
}

/// <summary>
/// De mensen in dit huishouden: wie er meekijkt, een huisgenoot uitnodigen, deelnemen met een code,
/// of het huishouden verlaten.
///
/// Wat mag en wat niet bepaalt de server (alleen de eigenaar nodigt uit en haalt mensen weg); de app
/// verbergt de knoppen alleen, zodat niemand op iets tikt dat toch geweigerd wordt.
/// </summary>
public sealed partial class HuishoudenViewModel(ApiClient api, AuthService auth) : BaseViewModel
{
    /// <summary>Een code is acht letters en cijfers; het streepje in K7M2-9QXH is alleen voor het oog.</summary>
    private const int CodeLengte = 8;

    public ObservableCollection<LidRij> Leden { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KanUitnodigen), nameof(KanVerlaten))]
    private bool _jijBentEigenaar;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeeftCode))]
    private string? _code;

    [ObservableProperty]
    private string? _geldigTotTekst;

    /// <summary>Wat de gebruiker intikt bij "deelnemen met een code".</summary>
    [ObservableProperty]
    private string _codeInvoer = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeeftBericht))]
    private string? _bericht;

    [ObservableProperty]
    private bool _verlatenBevestigen;

    [ObservableProperty]
    private bool _geladen;

    public bool HeeftCode => !string.IsNullOrEmpty(Code);
    public bool HeeftBericht => !string.IsNullOrEmpty(Bericht);
    public bool KanUitnodigen => JijBentEigenaar;
    public bool KanVerlaten => !JijBentEigenaar && Geladen;
    public bool VerlatenKnopZichtbaar => KanVerlaten && !VerlatenBevestigen;

    partial void OnVerlatenBevestigenChanged(bool value) => OnPropertyChanged(nameof(VerlatenKnopZichtbaar));
    partial void OnGeladenChanged(bool value)
    {
        OnPropertyChanged(nameof(KanVerlaten));
        OnPropertyChanged(nameof(VerlatenKnopZichtbaar));
    }

    public string Titel => Taal.T("huishouden.titel");
    public string Uitleg => Taal.T("huishouden.uitleg");
    public string LedenKop => Taal.T("huishouden.leden");
    public string UitnodigenLabel => Taal.T("huishouden.uitnodigen");
    public string UitnodigenUitleg => Taal.T("huishouden.uitnodigen-uitleg");
    public string CodeLabel => Taal.T("huishouden.code-label");
    public string CodeDelenLabel => Taal.T("huishouden.code-delen");
    public string DeelnemenKop => Taal.T("huishouden.deelnemen");
    public string DeelnemenUitleg => Taal.T("huishouden.deelnemen-uitleg");
    public string CodePlaats => Taal.T("huishouden.code-plaats");
    public string DeelnemenKnop => Taal.T("huishouden.deelnemen-knop");
    public string VerlatenLabel => Taal.T("huishouden.verlaten");
    public string VerlatenUitleg => Taal.T("huishouden.verlaten-uitleg");
    public string VerlatenZekerTekst => Taal.T("huishouden.verlaten-zeker");
    public string VerlatenJaLabel => Taal.T("huishouden.verlaten-ja");
    public string VerwijderenLabel => Taal.T("huishouden.verwijderen");
    public string VerwijderJaLabel => Taal.T("huishouden.verwijder-ja");
    public string NeeLabel => Taal.T("huishouden.nee");

    [RelayCommand]
    private Task LadenAsync() => RunSafeAsync(async () =>
    {
        try
        {
            await VerversLedenAsync();
        }
        catch (ApiException ex) when (!ex.IsUnauthorized)
        {
            // Een lege lijst zonder uitleg leest als "er is niemand", en dat is niet wat er aan de hand is.
            ErrorMessage = ex.IsNetworkError ? ex.Message : Taal.T("huishouden.laden-mislukt");
        }
    }, auth);

    private async Task VerversLedenAsync()
    {
        var antwoord = await api.HuishoudenLedenAsync();
        Leden.Clear();
        foreach (var lid in antwoord.Leden.OrderByDescending(l => l.IsEigenaar).ThenBy(l => l.Email))
        {
            // Jezelf haal je er niet uit en de eigenaar al helemaal niet: dat is het verlaten van het
            // huishouden of het verwijderen van de woning, en daar zijn eigen knoppen voor.
            var kanVerwijderen = antwoord.JijBentEigenaar && !lid.IsJij && !lid.IsEigenaar;
            Leden.Add(new LidRij(lid, kanVerwijderen));
        }
        JijBentEigenaar = antwoord.JijBentEigenaar;
        Geladen = true;
    }

    [RelayCommand]
    private Task UitnodigenAsync() => RunSafeAsync(async () =>
    {
        Bericht = null;
        var uitnodiging = await api.UitnodigingMakenAsync();
        Code = uitnodiging.Code;
        var cultuur = Wattzicht.Shared.Taal.Teksten.Cultuur(Taal.Code);
        GeldigTotTekst = string.Format(Taal.T("huishouden.geldig-tot"),
            uitnodiging.GeldigTot.ToLocalTime().ToString("d MMMM yyyy", cultuur));
    }, auth);

    [RelayCommand]
    private async Task CodeDelenAsync()
    {
        if (string.IsNullOrWhiteSpace(Code)) return;

        await Share.Default.RequestAsync(new ShareTextRequest
        {
            Title = Taal.T("huishouden.uitnodigen"),
            Text = string.Format(Taal.T("huishouden.deel-tekst"), Code),
        });
    }

    [RelayCommand]
    private void VerwijderVragen(LidRij? rij)
    {
        if (rij is null) return;
        foreach (var ander in Leden) ander.Bevestigen = false;
        rij.Bevestigen = rij.KanVerwijderen;
    }

    [RelayCommand]
    private static void VerwijderAnnuleren(LidRij? rij)
    {
        if (rij is not null) rij.Bevestigen = false;
    }

    [RelayCommand]
    private Task VerwijderAsync(LidRij? rij) => RunSafeAsync(async () =>
    {
        if (rij is null || !rij.KanVerwijderen) return;
        Bericht = null;
        await api.LidVerwijderenAsync(rij.UserId);
        Bericht = string.Format(Taal.T("huishouden.lid-weg"), rij.Email);
        await VerversLedenAsync();
    }, auth);

    [RelayCommand]
    private Task DeelnemenAsync() => RunSafeAsync(async () =>
    {
        Bericht = null;
        var schoon = new string(CodeInvoer.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (schoon.Length == 0)
        {
            ErrorMessage = Taal.T("huishouden.code-leeg");
            return;
        }

        if (schoon.Length != CodeLengte)
        {
            ErrorMessage = Taal.T("huishouden.code-kort");
            return;
        }

        var antwoord = await api.UitnodigingAccepterenAsync($"{schoon[..4]}-{schoon[4..]}");
        await auth.HuishoudenGewisseldAsync(antwoord);
        CodeInvoer = string.Empty;
        await Shell.Current.GoToAsync(AppShell.Routes.Home);
    }, auth);

    [RelayCommand]
    private void VerlatenVragen() => VerlatenBevestigen = true;

    [RelayCommand]
    private void VerlatenAnnuleren() => VerlatenBevestigen = false;

    [RelayCommand]
    private Task VerlatenAsync() => RunSafeAsync(async () =>
    {
        Bericht = null;
        var antwoord = await api.HuishoudenVerlatenAsync();
        await auth.HuishoudenGewisseldAsync(antwoord);
        VerlatenBevestigen = false;
        await Shell.Current.GoToAsync(AppShell.Routes.Home);
    }, auth);
}
