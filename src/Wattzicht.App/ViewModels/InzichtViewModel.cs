using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wattzicht.App.Services;
using Wattzicht.Shared;

namespace Wattzicht.App.ViewModels;

/// <summary>Eén dag in de zonverwachting: een staafje met de dagnaam eronder.</summary>
public sealed class CoachDagRij(CoachDagDto dag, double hoogste)
{
    private const double MaxHoogte = 56;

    public string DagTekst => dag.Datum == DateOnly.FromDateTime(DateTime.Today)
        ? Taal.T("home.vandaag")
        : dag.Datum.ToString("ddd", Taal.Cultuur);

    public string KwhTekst => dag.VerwachtKwh is { } kwh ? kwh.ToString("0.#", Taal.Cultuur) : "–";

    /// <summary>Een dag met bijna niets houdt een streepje, anders lijkt de staaf vergeten.</summary>
    public double Hoogte => dag.VerwachtKwh is { } kwh && hoogste > 0 ? Math.Max(4, kwh / hoogste * MaxHoogte) : 2;
}

/// <summary>
/// De energieadviseur: wat levert het op, wat bleef er liggen, en welke grote keuze loont.
///
/// Vijf kaarten die elk hun eigen gegevens ophalen. Valt er één weg (geen Plus, te weinig gemeten, een
/// dienst die even niet antwoordt), dan zegt die kaart dat zelf en blijven de andere staan.
/// </summary>
public partial class InzichtViewModel(ApiClient api, AuthService auth) : BaseViewModel
{
    private readonly ApiClient _api = api;
    private readonly AuthService _auth = auth;
    private CancellationTokenSource? _batterijWacht;

    [ObservableProperty] private bool _isRefreshing;
    public bool Geladen { get; private set; }

    // ---- coach ----
    [ObservableProperty] private bool _heeftCoach;
    [ObservableProperty] private string _coachKop = string.Empty;
    [ObservableProperty] private string _coachTekst = string.Empty;
    [ObservableProperty] private string _coachActie = string.Empty;
    [ObservableProperty] private string _coachMaand = string.Empty;
    [ObservableProperty] private bool _heeftDagen;
    public ObservableCollection<CoachDagRij> Dagen { get; } = [];

    // ---- alles bij elkaar ----
    [ObservableProperty] private bool _heeftTotaal;
    [ObservableProperty] private string _totaalEur = string.Empty;
    [ObservableProperty] private string _totaalOpbouw = string.Empty;
    [ObservableProperty] private string _totaalTip = string.Empty;

    // ---- maandrapport ----
    [ObservableProperty] private DateOnly _maand = VorigeMaand();
    [ObservableProperty] private string _maandNaam = string.Empty;
    [ObservableProperty] private bool _heeftRapport;
    [ObservableProperty] private string _rapportBespaard = "–";
    [ObservableProperty] private string _rapportKosten = "–";
    [ObservableProperty] private string _rapportTerug = "–";
    [ObservableProperty] private string _rapportOpwek = "–";
    [ObservableProperty] private string _rapportGemist = string.Empty;
    [ObservableProperty] private string _rapportVergelijk = string.Empty;
    [ObservableProperty] private string _rapportBeste = string.Empty;
    [ObservableProperty] private string _rapportMelding = string.Empty;
    [ObservableProperty] private bool _kanVolgendeMaand;

    // ---- batterij ----
    [ObservableProperty] private double _batterijKwh = 10;
    [ObservableProperty] private string _batterijPrijs = "6000";
    [ObservableProperty] private string _batterijMaatTekst = "10 kWh";
    [ObservableProperty] private string _batterijUitkomst = "–";
    [ObservableProperty] private string _batterijTerug = string.Empty;
    [ObservableProperty] private string _batterijZelf = string.Empty;
    [ObservableProperty] private string _batterijBasis = string.Empty;

    // ---- contract ----
    [ObservableProperty] private bool _heeftContract;
    [ObservableProperty] private string _contractKop = string.Empty;
    [ObservableProperty] private string _contractVast = "–";
    [ObservableProperty] private string _contractDynamisch = "–";
    [ObservableProperty] private string _contractUitleg = string.Empty;

    // ---- vergelijking ----
    [ObservableProperty] private int _bewoners;
    [ObservableProperty] private string _bewonersTekst = "–";
    [ObservableProperty] private string _vergelijkKop = string.Empty;
    [ObservableProperty] private string _vergelijkUitleg = string.Empty;
    [ObservableProperty] private bool _heeftBalken;
    [ObservableProperty] private double _balkEigen;
    [ObservableProperty] private double _balkGemiddeld;
    [ObservableProperty] private string _balkEigenTekst = string.Empty;
    [ObservableProperty] private string _balkGemiddeldTekst = string.Empty;

    private static DateOnly VorigeMaand()
    {
        var nu = DateTime.Today;
        return new DateOnly(nu.Year, nu.Month, 1).AddMonths(-1);
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        await RunSafeAsync(async () =>
        {
            var coach = LaadCoachAsync();
            await Task.WhenAll(coach, LaadTotaalAsync(), LaadRapportAsync(), LaadBatterijAsync(), LaadContractAsync(), LaadVergelijkingAsync());
            Geladen = true;
        }, _auth);
        IsRefreshing = false;
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsRefreshing = true;
        await LoadAsync();
    }

    /// <summary>Eén kaart ophalen. Een verlopen sessie gaat naar de gewone afhandeling; al het andere zegt de kaart zelf.</summary>
    private static async Task KaartAsync(Func<Task> laad, Action<string> melding)
    {
        try
        {
            await laad();
        }
        catch (ApiException ex) when (!ex.IsUnauthorized)
        {
            melding((int?)ex.StatusCode == 402 ? Taal.T("inzicht.hoort-bij-plus") : ex.Message);
        }
    }

    private Task LaadCoachAsync() => KaartAsync(async () =>
    {
        var c = await _api.CoachAsync();
        CoachKop = c.Kop;
        CoachTekst = c.Tekst;
        CoachActie = c.Actie ?? string.Empty;
        CoachMaand = MaandZin(c);
        var hoogste = c.Dagen.Max(d => d.VerwachtKwh) ?? 0;
        Dagen.Clear();
        foreach (var dag in c.Dagen.Where(d => d.VerwachtKwh is not null)) Dagen.Add(new CoachDagRij(dag, hoogste));
        HeeftDagen = Dagen.Count > 1;
        HeeftCoach = true;
    }, tekst => { CoachKop = tekst; HeeftCoach = true; });

    /// <summary>"Deze maand € 21,40 bespaard. Ga je zo door, dan wordt het ongeveer € 47."</summary>
    internal static string MaandZin(CoachDto c)
    {
        if (c.MaandEur <= 0) return string.Empty;
        var zin = string.Format(Taal.T("inzicht.maand-tot-nu"), Euro(c.MaandEur));
        return c.MaandVerwachtEur is { } v && v > c.MaandEur
            ? zin + " " + string.Format(Taal.T("inzicht.maand-verwacht"), EuroRond(v))
            : zin;
    }

    /// <summary>Besparing en laadvergoeding samen. Zonder cijfers blijft de kaart weg; een nul zegt hier niets.</summary>
    private Task LaadTotaalAsync() => KaartAsync(async () =>
    {
        var t = await _api.TotaalAsync();
        TotaalEur = EuroRond(t.TotaalEur);
        TotaalOpbouw = t.VergoedingEur is { } v
            ? string.Format(Taal.T("inzicht.totaal-samen"), EuroRond(t.BespaardEur), EuroRond(v), EuroRond(t.UitbetaaldEur ?? 0))
            : string.Format(Taal.T("inzicht.totaal-besparing"), t.Dagen);
        TotaalTip = t.MogelijkPerJaarEur is { } m
            ? string.Format(Taal.T("inzicht.totaal-mogelijk"), EuroRond(m))
            : t.LaadcashGekoppeld && t.VergoedingEur is null ? Taal.T("meer.laadvergoeding-volgt") : string.Empty;
        HeeftTotaal = t.TotaalEur > 0;
    }, _ => HeeftTotaal = false);

    private Task LaadRapportAsync() => KaartAsync(async () =>
    {
        MaandNaam = Maand.ToString("MMMM yyyy", Taal.Cultuur);
        KanVolgendeMaand = Maand < new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        var r = await _api.MaandrapportAsync(Maand.Year, Maand.Month);
        HeeftRapport = r.Dagen > 0;
        RapportMelding = r.Dagen > 0
            ? r.MeterkastGemeten ? string.Empty : Taal.T("inzicht.rapport-geen-meterkast")
            : Taal.T("inzicht.rapport-leeg");

        RapportBespaard = Euro(r.BespaardEur);
        RapportOpwek = Kwh(r.PvKwh);
        RapportKosten = r.KostenEur is { } k ? Euro(k) : "–";
        RapportTerug = r.TerugleveringEur is { } t ? Euro(t) : "–";
        RapportGemist = r is { GemistEur: > 0.5m, GemistKwh: { } gk }
            ? string.Format(Taal.T("inzicht.rapport-gemist"), Kwh(gk), Euro(r.GemistEur.Value))
            : string.Empty;
        RapportBeste = r is { BesteDag: { } dag, BesteDagEur: { } eur }
            ? string.Format(Taal.T("inzicht.rapport-beste"), dag.ToString("dddd d MMMM", Taal.Cultuur), Euro(eur))
            : string.Empty;
        RapportVergelijk = r.VorigeMaandEur is { } vorige && vorige > 0 && r.Dagen > 0
            ? string.Format(Taal.T(r.BespaardEur >= vorige ? "inzicht.rapport-meer" : "inzicht.rapport-minder"),
                Euro(Math.Abs(r.BespaardEur - vorige)))
            : string.Empty;
    }, tekst => { HeeftRapport = false; RapportMelding = tekst; });

    [RelayCommand]
    private Task VorigeMaandKiezenAsync()
    {
        Maand = Maand.AddMonths(-1);
        return RunSafeAsync(LaadRapportAsync, _auth);
    }

    [RelayCommand]
    private Task VolgendeMaandKiezenAsync()
    {
        if (!KanVolgendeMaand) return Task.CompletedTask;
        Maand = Maand.AddMonths(1);
        return RunSafeAsync(LaadRapportAsync, _auth);
    }

    // ---- batterij: rekent mee terwijl je schuift ----

    partial void OnBatterijKwhChanged(double value)
    {
        var heel = Math.Round(value);
        BatterijMaatTekst = heel.ToString("0", Taal.Cultuur) + " kWh";
        _ = BatterijStraksAsync();
    }

    partial void OnBatterijPrijsChanged(string value) => _ = BatterijStraksAsync();

    /// <summary>Een schuif geeft tientallen waarden per seconde; pas als hij stilligt vragen we het de server.</summary>
    private async Task BatterijStraksAsync()
    {
        _batterijWacht?.Cancel();
        var wacht = _batterijWacht = new CancellationTokenSource();
        try
        {
            await Task.Delay(350, wacht.Token);
            if (Geladen) await LaadBatterijAsync();
        }
        catch (OperationCanceledException)
        {
            // Er kwam een nieuwere waarde.
        }
        catch (Exception)
        {
            BatterijUitkomst = "–";
        }
    }

    private Task LaadBatterijAsync() => KaartAsync(async () =>
    {
        var prijs = decimal.TryParse(BatterijPrijs.Replace(".", string.Empty).Replace(',', '.'),
            NumberStyles.Float, CultureInfo.InvariantCulture, out var p) && p > 0 ? p : (decimal?)null;
        var b = await _api.BatterijSimulatieAsync(Math.Round(BatterijKwh), prijs);

        if (b.PerJaarEur is not { } jaar)
        {
            BatterijUitkomst = Taal.T("inzicht.batterij-te-weinig");
            BatterijTerug = BatterijZelf = string.Empty;
            BatterijBasis = string.Format(Taal.T("inzicht.batterij-dagen"), b.Dagen);
            return;
        }

        BatterijUitkomst = string.Format(Taal.T("inzicht.batterij-per-jaar"), EuroRond(jaar));
        BatterijTerug = b.TerugverdientijdJaar is { } jaren
            ? jaren > 25
                ? Taal.T("inzicht.batterij-nooit")
                : string.Format(Taal.T("inzicht.batterij-terug"), jaren.ToString("0.#", Taal.Cultuur))
            : jaar <= 0 ? Taal.T("inzicht.batterij-nooit") : string.Empty;
        BatterijZelf = b is { ZelfvoorzienendNu: { } nu, ZelfvoorzienendMet: { } met } && met > nu
            ? string.Format(Taal.T("inzicht.batterij-zelf"), nu, met)
            : string.Empty;
        BatterijBasis = (b.HeeftAlBatterij ? Taal.T("inzicht.batterij-tweede") + " " : string.Empty)
            + string.Format(Taal.T(b.HeelJaar ? "inzicht.batterij-basis-jaar" : "inzicht.batterij-basis-kort"), b.Dagen);
    }, tekst => { BatterijUitkomst = tekst; BatterijTerug = BatterijZelf = BatterijBasis = string.Empty; });

    private Task LaadContractAsync() => KaartAsync(async () =>
    {
        var c = await _api.ContractVergelijkingAsync();
        HeeftContract = c.Genoeg;
        if (!c.Genoeg)
        {
            ContractKop = Taal.T("inzicht.contract-te-weinig");
            ContractUitleg = string.Format(Taal.T("inzicht.contract-nodig"), c.UrenGemeten / 24, c.UrenNodig / 24);
            return;
        }

        var verschil = c.PerMaandVerschilEur ?? 0;
        ContractKop = Math.Abs(verschil) < 2
            ? Taal.T("inzicht.contract-gelijk")
            : string.Format(Taal.T(verschil > 0 ? "inzicht.contract-dynamisch-wint" : "inzicht.contract-vast-wint"),
                EuroRond(Math.Abs(verschil)));
        ContractVast = Euro(c.VastEur ?? 0);
        ContractDynamisch = Euro(c.DynamischEur ?? 0);
        ContractUitleg = string.Format(Taal.T("inzicht.contract-basis"),
                c.Van?.ToString("d MMM", Taal.Cultuur), c.Tot?.ToString("d MMM", Taal.Cultuur), Kwh(c.AfnameKwh))
            + (c.EigenTarief ? string.Empty : " " + Taal.T("inzicht.contract-geen-tarief"));
    }, tekst => { HeeftContract = false; ContractKop = tekst; ContractUitleg = string.Empty; });

    private Task LaadVergelijkingAsync() => KaartAsync(async () =>
    {
        var v = await _api.WoningVergelijkingAsync();
        ToonVergelijking(v);
    }, tekst => { HeeftBalken = false; VergelijkKop = tekst; VergelijkUitleg = string.Empty; });

    private void ToonVergelijking(WoningVergelijkingDto v)
    {
        Bewoners = v.Bewoners ?? 0;
        BewonersTekst = Bewoners > 0 ? Bewoners.ToString(Taal.Cultuur) : "–";
        HeeftBalken = v is { EigenKwhPerJaar: not null, GemiddeldKwh: not null };

        if (v.EigenKwhPerJaar is not { } eigen)
        {
            VergelijkKop = Taal.T("inzicht.vergelijk-te-weinig");
            VergelijkUitleg = string.Format(Taal.T("inzicht.vergelijk-nodig"), v.Dagen, v.DagenNodig);
            return;
        }

        if (v is not { GemiddeldKwh: { } gemiddeld, VerschilProcent: { } procent })
        {
            VergelijkKop = string.Format(Taal.T("inzicht.vergelijk-eigen"), Kwh(eigen));
            VergelijkUitleg = Taal.T("inzicht.vergelijk-vul-in");
            return;
        }

        VergelijkKop = Math.Abs(procent) < 5
            ? Taal.T("inzicht.vergelijk-gelijk")
            : string.Format(Taal.T(procent < 0 ? "inzicht.vergelijk-minder" : "inzicht.vergelijk-meer"), Math.Abs(procent));
        VergelijkUitleg = string.Format(Taal.T(v.ZonderAuto ? "inzicht.vergelijk-basis-auto" : "inzicht.vergelijk-basis"), v.Dagen, v.Bron);

        var hoogste = Math.Max(eigen, gemiddeld);
        BalkEigen = eigen / hoogste;
        BalkGemiddeld = gemiddeld / hoogste;
        BalkEigenTekst = Kwh(eigen);
        BalkGemiddeldTekst = Kwh(gemiddeld);
    }

    [RelayCommand]
    private Task MeerBewonersAsync() => ZetBewonersAsync(Bewoners + 1);

    [RelayCommand]
    private Task MinderBewonersAsync() => ZetBewonersAsync(Bewoners - 1);

    private Task ZetBewonersAsync(int aantal)
    {
        if (aantal is < 1 or > 12) return Task.CompletedTask;
        return RunSafeAsync(async () =>
        {
            await _api.WoningBijwerkenAsync(new UpdateHouseholdRequest(Bewoners: aantal));
            await LaadVergelijkingAsync();
        }, _auth);
    }

    private static string Euro(decimal bedrag) => (bedrag < 0 ? "-€ " : "€ ") + Math.Abs(bedrag).ToString("N2", Taal.Cultuur);
    private static string EuroRond(decimal bedrag) => "€ " + bedrag.ToString("N0", Taal.Cultuur);
    private static string Kwh(double kwh) => kwh.ToString(kwh >= 100 ? "N0" : "0.#", Taal.Cultuur) + " kWh";
}
