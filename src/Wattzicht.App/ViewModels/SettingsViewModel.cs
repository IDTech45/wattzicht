using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wattzicht.App.Services;
using Wattzicht.Shared;

namespace Wattzicht.App.ViewModels;

public partial class SettingsViewModel : BaseViewModel
{
    private static readonly CultureInfo Nl = CultureInfo.GetCultureInfo("nl-NL");

    private readonly ApiClient _api;
    private readonly AuthService _auth;

    // ---- Tarief ----
    [ObservableProperty] private string _importTariff = "0,30";
    [ObservableProperty] private string _exportTariff = "0,08";
    [ObservableProperty] private string _feedInCost = "0,00";
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HasFeedInCostError))] private string? _feedInCostError;
    public bool HasFeedInCostError => !string.IsNullOrWhiteSpace(FeedInCostError);
    [ObservableProperty] private bool _isDynamic;
    [ObservableProperty] private bool _isSavingTariff;
    [ObservableProperty] private string? _tariffSavedText;

    [ObservableProperty][NotifyPropertyChangedFor(nameof(HasImportTariffError))] private string? _importTariffError;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HasExportTariffError))] private string? _exportTariffError;
    public bool HasImportTariffError => !string.IsNullOrEmpty(ImportTariffError);
    public bool HasExportTariffError => !string.IsNullOrEmpty(ExportTariffError);

    // ---- Weergave ----
    //
    // Donker is de standaard, net als op de site. Geen "volg mijn telefoon": dan ziet de ene
    // bewoner een andere app dan de andere en kan een eigen keuze het systeem niet overrulen.
    public bool IsDonkerThema
    {
        get => ThemaVoorkeur.IsDonker;
        set
        {
            if (ThemaVoorkeur.IsDonker == value) return;
            ThemaVoorkeur.IsDonker = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ThemaStand));
            OnPropertyChanged(nameof(ThemaKnopKleur));
        }
    }

    // ---- Taal ----
    /// <summary>De drie talen, in de taal zelf.</summary>
    public IReadOnlyList<TaalKeuze> Talen { get; } = Taal.Keuzes;

    /// <summary>
    /// De gekozen taal. Zetten past de hele app meteen aan: elk label in de XAML hangt aan
    /// <see cref="Taal.Nu"/> en ververst zichzelf, dus er is geen herstart nodig.
    /// </summary>
    public TaalKeuze GekozenTaal
    {
        get => Talen.FirstOrDefault(t => t.Code == Taal.Code) ?? Talen[0];
        set
        {
            if (value is null || value.Code == Taal.Code) return;
            Taal.Zet(value.Code);
            OnPropertyChanged();

            // De teksten die uit de viewmodel komen (de LaadCash-tegel komt van de server) hangen
            // niet aan de indexer; die halen we opnieuw op.
            _ = LoadAsync();
        }
    }

    // ---- Je woning ----
    [ObservableProperty] private string _woningNaam = string.Empty;
    [ObservableProperty] private string _plaats = string.Empty;
    [ObservableProperty] private string _piekVermogen = string.Empty;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HeeftWoningFout))] private string? _woningFout;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HeeftWoningBewaard))] private string? _woningBewaard;

    /// <summary>
    /// Of we de plaats hebben kunnen vinden. Zonder plaats geen zonverwachting, en dat is precies
    /// wat hier moet staan in plaats van alleen "geen verwachting beschikbaar" op het adviesscherm.
    /// </summary>
    [ObservableProperty][NotifyPropertyChangedFor(nameof(ZonStatus))] private bool _heeftLocatie;

    public bool HeeftWoningFout => !string.IsNullOrEmpty(WoningFout);
    public bool HeeftWoningBewaard => !string.IsNullOrEmpty(WoningBewaard);

    public string ZonStatus => Taal.T(HeeftLocatie ? "woning.zon-aan" : "woning.zon-uit");

    /// <summary>Wat wij uit de eigen metingen schatten; leeg als er te weinig zonnige dagen zijn.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeeftSchatting))]
    [NotifyPropertyChangedFor(nameof(SchattingTekst))]
    private double? _geschatPiek;

    public bool HeeftSchatting => GeschatPiek is not null;

    /// <summary>
    /// Wat de omvormer zelf over de installatie meldt.
    ///
    /// Staat er een aantal panelen, dan hoeft hier niets meer ingevuld te worden en zegt de app dat
    /// ook. Het veld blijft staan voor merken die er niets over vertellen.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeeftPanelen))]
    [NotifyPropertyChangedFor(nameof(PanelenTekst))]
    private int? _panelen;

    public bool HeeftPanelen => Panelen is > 0;

    public string PanelenTekst => Panelen is { } aantal and > 0
        ? string.Format(Taal.T(aantal == 1 ? "woning.paneel-gevonden" : "woning.panelen-gevonden"), aantal)
        : string.Empty;

    public string SchattingTekst => GeschatPiek is { } kwp
        ? string.Format(Taal.T("woning.schatting"), kwp.ToString("0.#", Nl))
        : string.Empty;

    /// <summary>
    /// De schatting overnemen in het veld.
    ///
    /// Niet stilletjes invullen: het blijft een schatting uit onze eigen metingen, en wie zijn
    /// offerte erbij pakt hoort een ander getal te kunnen neerzetten zonder dat wij het overschrijven.
    /// </summary>
    [RelayCommand]
    private void SchattingOvernemen()
    {
        if (GeschatPiek is { } kwp)
        {
            PiekVermogen = kwp.ToString("0.#", Nl);
        }
    }

    /// <summary>
    /// Plaats en piekvermogen opslaan.
    ///
    /// De plaats is hier het belangrijkste veld: zonder plaats hebben we geen coordinaten, zonder
    /// coordinaten geen zonverwachting, en dan staat er op het adviesscherm "vul je postcode in"
    /// terwijl er nergens een postcodeveld was. Het piekvermogen maakt van die verwachting een getal
    /// in kilowatturen voor dit dak in plaats van voor een gemiddeld dak.
    /// </summary>
    [RelayCommand]
    private async Task WoningOpslaanAsync()
    {
        WoningFout = null;
        WoningBewaard = null;

        double? kwp = null;
        var ingevuld = PiekVermogen.Trim().Replace('.', ',');
        if (!string.IsNullOrWhiteSpace(ingevuld))
        {
            if (!double.TryParse(ingevuld, System.Globalization.NumberStyles.Float, Nl, out var waarde)
                || waarde <= 0 || waarde > 100)
            {
                WoningFout = Taal.T("woning.piek-fout");
                return;
            }

            kwp = waarde;
        }

        await RunSafeAsync(async () =>
        {
            var woning = await _api.WoningBijwerkenAsync(new UpdateHouseholdRequest(
                Name: string.IsNullOrWhiteSpace(WoningNaam) ? null : WoningNaam.Trim(),
                PostalCode: string.IsNullOrWhiteSpace(Plaats) ? null : Plaats.Trim(),
                City: string.IsNullOrWhiteSpace(Plaats) ? null : Plaats.Trim(),
                PvPeakKw: kwp));

            HeeftLocatie = woning.HasLocation;
            WoningBewaard = Taal.T(woning.HasLocation ? "woning.bewaard" : "woning.plaats-niet-gevonden");
            _auth.ZetHuishouden(woning);
            OnPropertyChanged(nameof(HouseholdName));
        }, _auth);
    }

    /// <summary>De velden van de woning vullen met wat we al weten.</summary>
    private void VulWoningVelden()
    {
        var woning = _auth.Household;
        if (woning is null) return;

        WoningNaam = woning.Name;
        // Plaats of postcode: één veld voor de bewoner, want voor het opzoeken van coordinaten maakt
        // het niet uit en twee velden voor hetzelfde doel is een vraag te veel.
        Plaats = !string.IsNullOrWhiteSpace(woning.City) ? woning.City! : woning.PostalCode ?? string.Empty;
        PiekVermogen = woning.PvPeakKw is { } kwp ? kwp.ToString("0.##", Nl) : string.Empty;
        HeeftLocatie = woning.HasLocation;
        GeschatPiek = woning.PvPeakKwGeschat;
        Panelen = woning.PvPanelCount;
    }

    /// <summary>Aan of Uit in woorden; een kleurverschil alleen is te weinig om op af te gaan.</summary>
    public string ThemaStand => Taal.T(IsDonkerThema ? "meer.aan" : "meer.uit");

    /// <summary>
    /// De knop van de schakelaar.
    ///
    /// Wit staat goed op de groene baan als hij aan staat, maar uit staat hij op een witte kaart en
    /// dan zie je hem niet. Daarom uit: grijs met genoeg contrast, en dat grijs komt uit Colors.xaml
    /// in plaats van als losse kleurcode hier. Op een eigen code liep de kleurcontrole stuk, en het
    /// grijs van de tekst past hier ook beter: het trekt naar het navy van de rest.
    /// </summary>
    public Color ThemaKnopKleur => IsDonkerThema ? Colors.White : ThemeColors.Get("TextMuted");

    // ---- Je gegevens meenemen ----
    /// <summary>
    /// Alle dagcijfers als CSV, via het deelvenster van de telefoon.
    ///
    /// Het is jouw meting; je hoort hem mee te kunnen nemen, en dat staat ook zo in de privacywet.
    /// Delen in plaats van downloaden: dan kies je zelf of het naar je mail, je schijf of een
    /// spreadsheet gaat.
    /// </summary>
    [RelayCommand]
    private async Task GegevensDelenAsync()
    {
        try
        {
            IsBusy = true;
            var csv = await _api.ExportCsvAsync();

            var pad = Path.Combine(FileSystem.CacheDirectory,
                $"wattzicht-{DateTime.Now:yyyy-MM-dd}.csv");
            await File.WriteAllTextAsync(pad, csv);

            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = Taal.T("gegevens.titel"),
                File = new ShareFile(pad),
            });
        }
        catch (ApiException ex)
        {
            ErrorMessage = ex.Message;
        }
        catch (Exception)
        {
            ErrorMessage = Taal.T("gegevens.mislukt");
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ---- Wachtwoord ----
    [ObservableProperty] private string _huidigWachtwoord = string.Empty;
    [ObservableProperty] private string _nieuwWachtwoord = string.Empty;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HeeftWachtwoordBericht))] private string? _wachtwoordBericht;
    [ObservableProperty] private bool _wachtwoordOpen;

    public bool HeeftWachtwoordBericht => !string.IsNullOrEmpty(WachtwoordBericht);

    /// <summary>Het blok open- en dichtklappen; dicht is de normale toestand.</summary>
    [RelayCommand]
    private void WachtwoordSchakelen()
    {
        WachtwoordOpen = !WachtwoordOpen;
        WachtwoordBericht = null;
    }

    /// <summary>
    /// Je wachtwoord wijzigen.
    ///
    /// Dit kon helemaal niet: je kreeg er bij het aanmelden een en daar zat je aan vast. Het huidige
    /// wachtwoord moet mee, ook al ben je ingelogd: een telefoon die even op tafel ligt hoort niet
    /// genoeg te zijn om iemand buiten te sluiten.
    /// </summary>
    [RelayCommand]
    private async Task WachtwoordOpslaanAsync()
    {
        WachtwoordBericht = null;

        if (NieuwWachtwoord.Length < 8)
        {
            WachtwoordBericht = Taal.T("inlog.wachtwoord-te-kort");
            return;
        }

        try
        {
            IsBusy = true;
            var vernieuwd = await _api.WachtwoordWijzigenAsync(HuidigWachtwoord, NieuwWachtwoord);
            await _auth.WachtwoordGewijzigdAsync(vernieuwd);

            HuidigWachtwoord = string.Empty;
            NieuwWachtwoord = string.Empty;
            WachtwoordOpen = false;
            WachtwoordBericht = Taal.T("wachtwoord.gewijzigd");
        }
        catch (ApiException ex)
        {
            // De server zegt precies wat er mis is: verkeerd huidig wachtwoord, te kort, of een
            // account dat met Google of Apple is aangemaakt en dus geen wachtwoord heeft.
            WachtwoordBericht = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ---- Contract inlezen ----
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HeeftContractResultaat))] private string? _contractResultaat;

    public bool HeeftContractResultaat => !string.IsNullOrEmpty(ContractResultaat);

    /// <summary>
    /// De tarieven uit een energiecontract of jaarafrekening halen.
    ///
    /// Vier bedragen overtikken uit een pdf is precies het soort werk waar iemand op afhaakt, en
    /// zonder die bedragen klopt elke besparing in de app niet. De pdf heeft ze al.
    ///
    /// We vullen de velden, maar slaan niets op: de bewoner ziet eerst staan wat wij gelezen hebben
    /// en waar het vandaan komt, en drukt daarna zelf op opslaan.
    /// </summary>
    [RelayCommand]
    private async Task ContractLezenAsync()
    {
        ContractResultaat = null;

        try
        {
            var keuze = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = Taal.T("contract.kies-bestand"),
                FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    [DevicePlatform.Android] = ["application/pdf", "text/plain", "application/octet-stream"],
                    [DevicePlatform.iOS] = ["com.adobe.pdf", "public.plain-text"],
                    [DevicePlatform.WinUI] = [".pdf", ".txt"],
                }),
            });

            if (keuze is null) return;

            IsBusy = true;

            // Twee dingen kunnen in zo'n pdf staan: de tarieven uit een contract en de kilowatturen
            // uit een maandoverzicht. Welke van de twee weet de bewoner vaak zelf niet, dus kijken we
            // naar allebei en vertellen we wat we gevonden hebben.
            var regels = new List<string>();
            TariefVoorstelDto? voorstel = null;
            var ietsGevonden = false;

            try
            {
                await using var tariefStroom = await keuze.OpenReadAsync();
                voorstel = await _api.LeesTarievenAsync(tariefStroom, keuze.FileName, "application/pdf");
            }
            catch (ApiException ex) when (!ex.IsUnauthorized)
            {
                // Geen tarieven erin; misschien wel maandcijfers. De melding bewaren we voor het
                // geval er straks ook geen cijfers blijken te staan.
                regels.Add(ex.Message);
            }

            try
            {
                await using var verbruikStroom = await keuze.OpenReadAsync();
                var verbruik = await _api.LeesVerbruikAsync(verbruikStroom, keuze.FileName, "application/pdf");

                foreach (var maand in verbruik.Maanden.TakeLast(3))
                {
                    var naam = new DateTime(maand.Maand.Year, maand.Maand.Month, 1).ToString("MMMM yyyy", Nl);
                    regels.Add(string.Format(Taal.T("verbruik.maand"), naam, maand.AfnameKwh.ToString("0", Nl)));

                    if (maand.OnzeAfnameKwh is { } onze)
                    {
                        regels.Add(string.Format(Taal.T("verbruik.wij-maten"), onze.ToString("0", Nl)));
                    }
                }

                ietsGevonden |= verbruik.Maanden.Count > 0;

                if (verbruik.Maanden.Count > 3)
                {
                    regels.Add(string.Format(Taal.T("verbruik.en-meer"), verbruik.Maanden.Count));
                }
            }
            catch (ApiException ex) when (!ex.IsUnauthorized && voorstel is not null)
            {
                // Tarieven gevonden, geen maandcijfers: dat is een contract en geen overzicht. Niets
                // aan de hand, en de melding hoeft de bewoner niet te zien.
                _ = ex;
            }

            if (voorstel?.Levering is { } levering)
            {
                ImportTariff = levering.EuroPerKwh.ToString("0.00", Nl);
                regels.Add(string.Format(Taal.T("contract.gevonden-levering"), levering.EuroPerKwh.ToString("0.00", Nl)));
            }

            if (voorstel?.Teruglevering is { } terug)
            {
                ExportTariff = terug.EuroPerKwh.ToString("0.00", Nl);
                regels.Add(string.Format(Taal.T("contract.gevonden-teruglevering"), terug.EuroPerKwh.ToString("0.00", Nl)));
            }

            if (voorstel?.Terugleverkosten is { } kosten)
            {
                FeedInCost = kosten.EuroPerKwh.ToString("0.000", Nl);
                regels.Add(string.Format(Taal.T("contract.gevonden-terugleverkosten"), kosten.EuroPerKwh.ToString("0.000", Nl)));
            }

            // Staat de energiebelasting los vermeld, dan is de leveringsprijs nog niet wat iemand
            // per kilowattuur betaalt. Dat zeggen we, en we tellen het niet stiekem op: welke
            // belasting al in welk bedrag zit verschilt per leverancier.
            if (voorstel is { PrijsIsAllIn: false, Energiebelasting: { } belasting })
            {
                regels.Add(string.Format(Taal.T("contract.losse-belasting"), belasting.EuroPerKwh.ToString("0.00", Nl)));
            }

            if (voorstel is not null)
            {
                ietsGevonden = true;
                regels.Add(Taal.T("contract.controleer"));
            }

            if (ietsGevonden)
            {
                ContractResultaat = string.Join(" ", regels);
                return;
            }

            // Niets gevonden. Dit is het enige punt waarop vaststaat dat wij dit formaat niet
            // kennen, dus hier melden we het, met de uitgelezen tekst erbij. Anders komen we er
            // alleen achter als deze bewoner toevallig belt.
            ContractResultaat = Taal.T("contract.niets-gevonden");

            try
            {
                await using var meldStroom = await keuze.OpenReadAsync();
                await _api.MeldOnleesbaarAsync(meldStroom, keuze.FileName, "application/pdf");
            }
            catch (Exception)
            {
                // De melding is voor ons, niet voor de bewoner. Mislukt die, dan merkt hij er niets
                // van: hij heeft al gelezen dat er niets in stond.
            }
        }
        catch (ApiException ex)
        {
            ContractResultaat = ex.Message;
        }
        catch (Exception)
        {
            ContractResultaat = Taal.T("contract.mislukt");
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ---- Historie uit het portaal van de fabrikant ----
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HeeftImportResultaat))] private string? _importResultaat;

    public bool HeeftImportResultaat => !string.IsNullOrEmpty(ImportResultaat);

    /// <summary>
    /// Een export uit het portaal van de fabrikant inlezen.
    ///
    /// Waarom dit in de app staat en niet alleen op de site: het bestand komt bij Enphase per mail
    /// binnen, en die mail staat op de telefoon. Hem daar openen en meteen uploaden is één stap;
    /// eerst naar een computer lopen is er een te veel.
    /// </summary>
    [RelayCommand]
    private async Task HistorieImporterenAsync()
    {
        ImportResultaat = null;
        IsBusy = true;
        try
        {
            // Zelfde pad als de knop bij je apparaten; zie HistorieInlezer.
            ImportResultaat = await _historie.KiesEnLeesAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ---- Installateur ----
    [ObservableProperty] private InstallerBrandingDto? _installer;
    [ObservableProperty] private string _installerName = string.Empty;
    [ObservableProperty] private string? _installerPhone;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HasInstallerPhone))] private bool _hasPhone;
    [ObservableProperty] private bool _hasQuoteUrl;
    [ObservableProperty] private string? _installerLogo;
    [ObservableProperty] private bool _hasInstallerLogo;

    /// <summary>
    /// Hangt er een installateur aan deze woning?
    ///
    /// Sinds iedereen zich zelf kan aanmelden is dat vaak niet zo: de server geeft dan 404 op
    /// /installer. De hele kaart bleef toch staan, met "Jouw installateur" boven een leeg veld, een
    /// schakelaar om iemand te laten meekijken die er niet is, en een knop die een offerte vroeg
    /// "bij " met niets erachter. Nu blijft het blok weg tot er een installateur is.
    /// </summary>
    [ObservableProperty] private bool _heeftInstallateur;

    /// <summary>Mag de installateur meekijken? Wijzigen slaat direct op.</summary>
    [ObservableProperty] private bool _installerAccess;
    [ObservableProperty] private string? _lastViewedText;
    private bool _syncingAccess;
    public bool HasInstallerPhone => HasPhone;

    // ---- Account ----
    public string HouseholdName => _auth.Household?.Name ?? "";
    public string VersionText => $"Wattzicht {AppConfig.Version} ({AppConfig.Build})";
    public string ApiText => AppConfig.ApiBaseUrl;

    private readonly PushService _push;

    // Pushmeldingen
    [ObservableProperty] private bool _notifyAlerts = true;
    [ObservableProperty] private bool _notifySurplus = true;

    /// <summary>Eén bericht per maand met wat die maand heeft gedaan.</summary>
    [ObservableProperty] private bool _notifyMonthly = true;

    /// <summary>Het bericht vlak voor het beste laaduur begint.</summary>
    [ObservableProperty] private bool _notifySmartMoment = true;

    /// <summary>Het bericht 's avonds dat morgen een zonnig blok heeft.</summary>
    [ObservableProperty] private bool _notifyZonMorgen = true;
    private bool _syncingNotify;

    private readonly HistorieInlezer _historie;

    public SettingsViewModel(ApiClient api, AuthService auth, PushService push, HistorieInlezer historie)
    {
        _api = api;
        _auth = auth;
        _push = push;
        _historie = historie;
        Title = Taal.T("meer.instellingen");
    }

    partial void OnImportTariffChanged(string value) { ImportTariffError = null; TariffSavedText = null; }
    partial void OnExportTariffChanged(string value) { ExportTariffError = null; TariffSavedText = null; }
    partial void OnIsDynamicChanged(bool value) => TariffSavedText = null;

    // ---- Account verwijderen ----
    //
    // Weghalen moet kunnen vanuit de app zelf, en het moet echt weg zijn. Daarom twee keer vragen:
    // één keer wat het betekent, en daarna nog een keer of je het zeker weet. Niet om te pesten,
    // maar omdat dit het enige is in de app dat je niet terug kunt draaien.

    /// <summary>
    /// Naar het scherm waar je je maandopbrengsten zelf invult.
    ///
    /// Nodig voor wie geen export bij zijn fabrikant kan krijgen. Bij Enphase zit de dagreeks op het
    /// gratis plan achter slot en staat er in hun eigen app nergens een exportknop, terwijl de
    /// jaargrafiek met twaalf balkjes er wel staat.
    /// </summary>
    [RelayCommand]
    private Task MaandOpgaveAsync() => Shell.Current.GoToAsync(nameof(Pages.MaandOpgavePage));

    /// <summary>Opent het scherm met de mensen in dit huishouden.</summary>
    [RelayCommand]
    private Task HuishoudenOpenenAsync() =>
        Shell.Current.GoToAsync(nameof(Pages.HuishoudenPage));

    /// <summary>
    /// Opent het scherm waar iemand kwijt kan wat er beter kan, met "instellingen" als herkomst.
    /// </summary>
    [RelayCommand]
    private Task FeedbackOpenenAsync() =>
        Shell.Current.GoToAsync($"{nameof(Pages.FeedbackPage)}?scherm=instellingen");

    [RelayCommand]
    private async Task AccountVerwijderenAsync()
    {
        var zeker = await ConfirmAsync(
            Taal.T("meer.account-verwijderen"),
            Taal.T("meer.verwijderen-waarschuwing"),
            Taal.T("algemeen.verder"), Taal.T("algemeen.annuleren"));
        if (!zeker) return;

        var echt = await ConfirmAsync(
            Taal.T("meer.zeker-weten"),
            Taal.T("meer.verwijderen-definitief"),
            Taal.T("meer.ja-verwijder-alles"), Taal.T("meer.nee-laat-staan"));
        if (!echt) return;

        await RunSafeAsync(async () =>
        {
            await _api.VerwijderHuishoudenAsync();
            await _auth.LogoutAsync();
            await Shell.Current.GoToAsync(AppShell.Routes.Login);
        });
    }

    // ---- LaadCash ----
    //
    // Wattzicht en LaadCash zijn allebei van DoganTech, en wie thuis laadt laat geld liggen zolang
    // hij zijn ERE's niet laat inboeken. De server bepaalt wat er te tonen valt: wie al klant is
    // krijgt geen aanbieding meer, en wie "niet meer tonen" koos hoort er nooit meer iets over.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeeftLaadcash), nameof(LaadcashKanKoppelen), nameof(LaadcashGekoppeld),
        nameof(LaadcashNogNiet), nameof(LaadcashTitel), nameof(LaadcashTekst))]
    private LaadcashPromoDto? _laadcash;

    public bool HeeftLaadcash => Laadcash is { Show: true } or { KanKoppelen: true };
    public bool LaadcashKanKoppelen => Laadcash is { KanKoppelen: true };
    public bool LaadcashGekoppeld => Laadcash is { Linked: true };
    public bool LaadcashNogNiet => Laadcash is { Show: true, Linked: false };

    public string LaadcashTitel => Laadcash switch
    {
        { Linked: true } => Taal.T("meer.laadvergoeding"),
        { Show: true, Title: { } titel } => titel,
        _ => Taal.T("meer.verdien-geld-met-je-laadpaal"),
    };

    public string LaadcashTekst => Laadcash switch
    {
        { Linked: true, EarnedThisYearEur: { } eur } => string.Format(
            Taal.T("meer.laadvergoeding-bedrag"), eur.ToString("0", Taal.Cultuur), (Laadcash.PaidEur ?? 0).ToString("0", Taal.Cultuur)),
        { Linked: true } => Taal.T("meer.laadvergoeding-volgt"),
        _ => Laadcash?.Body ?? "",
    };

    /// <summary>Wie al klant is bij LaadCash koppelt dat account; de toestemming geeft hij daar, ingelogd.</summary>
    [RelayCommand]
    private Task LaadcashKoppelenAsync() => RunSafeAsync(async () =>
    {
        var link = (await _api.LaadcashKoppelLinkAsync()).Url;
        try
        {
            await Launcher.Default.OpenAsync(link);
        }
        catch (Exception)
        {
            await ShowAlertAsync(Taal.T("meer.openen-lukt-niet"), Taal.T("meer.offertepagina-niet-geopend"));
        }
    }, _auth);

    [RelayCommand]
    private async Task LaadcashOpenenAsync()
    {
        if (Laadcash?.DeepLink is not { Length: > 0 } link) return;

        // Eerst vastleggen dat hij geklikt heeft, dan pas openen. Andersom is de app weg voordat het
        // verzoek de deur uit is, en dan weten we niet wat er werkt.
        try { await _api.LaadcashActieAsync("tile", "clicked"); } catch (Exception) { }

        try
        {
            await Launcher.Default.OpenAsync(link);
        }
        catch (Exception)
        {
            // Geen app of browser die deze link aankan. Dat is niets om te melden en al helemaal
            // geen reden om de app te sluiten, en dat laatste gebeurde: dit commando geeft een Task
            // terug en er stond niets om de fout heen.
            await ShowAlertAsync(Taal.T("meer.openen-lukt-niet"), Taal.T("meer.offertepagina-niet-geopend"));
        }
    }

    // ---- Bevestiging van het e-mailadres ----
    //
    // Staat standaard op "bevestigd", zodat er niets knippert zolang we het nog niet weten. Pas als
    // /me zegt van niet komt de melding tevoorschijn.
    [ObservableProperty][NotifyPropertyChangedFor(nameof(ToonMailBevestigen))] private bool _mailBevestigd = true;

    [ObservableProperty][NotifyPropertyChangedFor(nameof(HeeftMailBericht))] private string? _mailBericht;

    public bool ToonMailBevestigen => !MailBevestigd;
    public bool HeeftMailBericht => !string.IsNullOrEmpty(MailBericht);

    /// <summary>Vraagt om een nieuwe bevestigingsmail en zegt wat eruit kwam.</summary>
    [RelayCommand]
    public async Task BevestigingsmailOpnieuwAsync()
    {
        MailBericht = null;
        try
        {
            var verstuurd = await _api.BevestigingsmailOpnieuwAsync();
            MailBericht = Taal.T(verstuurd ? "account.mail-verstuurd" : "account.even-wachten");
        }
        catch (ApiException ex)
        {
            MailBericht = ex.Message;
        }
    }

    public async Task LaadcashLadenAsync()
    {
        try { Laadcash = await _api.LaadcashPromoAsync(); }
        catch (Exception) { Laadcash = null; }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        VulWoningVelden();

        // Verse woninggegevens: de schatting van het piekvermogen rekent de server uit en die zit
        // niet in wat er bij het inloggen is bewaard.
        try
        {
            var woning = await _api.GetHouseholdAsync();
            _auth.ZetHuishouden(woning);
            VulWoningVelden();
        }
        catch (ApiException)
        {
            // Dan maar met wat we al hadden; de rest van het scherm werkt gewoon.
        }

        await LaadcashLadenAsync();

        try
        {
            MailBevestigd = (await _api.GetMeAsync()).EmailVerified;
        }
        catch (ApiException)
        {
            // Weten we het niet, dan geen melding. Een waarschuwing tonen omdat een aanroep
            // mislukte zou mensen laten denken dat er iets mis is met hun account.
            MailBevestigd = true;
        }

        await RunSafeAsync(async () =>
        {
            // Tarief en installateur onafhankelijk ophalen; een 404 op één van beide mag de rest niet blokkeren.
            try
            {
                var tariff = await _api.GetTariffAsync();
                ImportTariff = tariff.ImportTariffEur.ToString("0.00", Nl);
                ExportTariff = tariff.ExportTariffEur.ToString("0.00", Nl);
                FeedInCost = (tariff.FeedInCostEur ?? 0m).ToString("0.000", Nl);
                IsDynamic = tariff.IsDynamic;
            }
            catch (ApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound) { }

            try
            {
                Installer = await _api.GetInstallerAsync();
                InstallerName = string.IsNullOrWhiteSpace(Installer.Name) ? Taal.T("meer.je-installateur") : Installer.Name;
                InstallerPhone = Installer.Phone;
                HasPhone = !string.IsNullOrWhiteSpace(Installer.Phone);
                HasQuoteUrl = Uri.TryCreate(Installer.QuoteUrl, UriKind.Absolute, out _);
                InstallerLogo = Installer.LogoDataUrl;
                HasInstallerLogo = !string.IsNullOrWhiteSpace(Installer.LogoDataUrl);
                HeeftInstallateur = true;
            }
            catch (ApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                // Geen installateur aan deze woning. Geen fout, wel een reden om het blok weg te laten.
                HeeftInstallateur = false;
            }

            try
            {
                var access = await _api.GetInstallerAccessAsync();
                // De woning zonder installateur hangt onder Wattzicht zelf. Dat is geen bedrijf dat
                // meekijkt, dus hoort het hele blok weg te blijven en komt in plaats daarvan de
                // mogelijkheid om er alsnog een te koppelen.
                HeeftInstallateur = access.HeeftInstallateur;
                _syncingAccess = true;
                InstallerAccess = access.Granted;
                _syncingAccess = false;

                var log = await _api.GetAccessLogAsync();
                LastViewedText = log.Count == 0
                    ? Taal.T("meer.nog-niet-bekeken")
                    : string.Format(Taal.T("meer.laatst-bekeken"), log[0].At.ToLocalTime().ToString("d MMM HH:mm", Nl));
            }
            catch (ApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound) { }
            finally { _syncingAccess = false; }

            try
            {
                var notify = await _api.GetNotificationSettingsAsync();
                _syncingNotify = true;
                NotifyAlerts = notify.Alerts;
                NotifySurplus = notify.Surplus;
                NotifyMonthly = notify.Monthly;
                NotifySmartMoment = notify.SmartMoment;
                NotifyZonMorgen = notify.ZonMorgen;
            }
            catch (ApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound) { }
            finally { _syncingNotify = false; }

            OnPropertyChanged(nameof(HouseholdName));
        }, _auth);
    }

    partial void OnNotifyAlertsChanged(bool value) => SaveNotifySettings();
    partial void OnNotifySurplusChanged(bool value) => SaveNotifySettings();
    partial void OnNotifyMonthlyChanged(bool value) => SaveNotifySettings();
    partial void OnNotifySmartMomentChanged(bool value) => SaveNotifySettings();
    partial void OnNotifyZonMorgenChanged(bool value) => SaveNotifySettings();

    /// <summary>
    /// Een schakelaar omzetten slaat meteen op.
    ///
    /// Dit is een async void, want hij hangt aan een property-wijziging. Alles wat hier omhoog komt
    /// vangt niemand meer op, dus staat er ook een vangnet voor fouten die geen ApiException zijn:
    /// het aanmelden voor meldingen loopt langs het toestel, en dat kan op zijn eigen manier
    /// weigeren.
    /// </summary>
    private async void SaveNotifySettings()
    {
        if (_syncingNotify) return;
        try
        {
            await _api.SetNotificationSettingsAsync(new NotificationSettingsDto(NotifyAlerts, NotifySurplus, NotifyMonthly, NotifySmartMoment, NotifyZonMorgen));
            // Iemand die meldingen aanzet, wil ze ook ontvangen: toestel (opnieuw) aanmelden en toestemming vragen.
            if (NotifyAlerts || NotifySurplus || NotifyMonthly || NotifySmartMoment || NotifyZonMorgen)
                await _push.RegisterAsync();
        }
        catch (ApiException ex)
        {
            ErrorMessage = ex.Message;
        }
        catch (Exception)
        {
            ErrorMessage = Taal.T("algemeen.er-ging-iets-mis");
        }
    }

    [ObservableProperty] private string _installateurCode = string.Empty;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HeeftKoppelFout))] private string? _koppelFout;
    [ObservableProperty] private bool _koppelBezig;

    public bool HeeftKoppelFout => !string.IsNullOrWhiteSpace(KoppelFout);

    /// <summary>
    /// De bewoner koppelt zijn installateur met de code die op diens offerte of sticker staat.
    ///
    /// Dit kon alleen op het moment van aanmelden. Wie zich zelf aanmeldde en pas daarna panelen liet
    /// leggen, of wisselde van bedrijf, kwam er nooit meer bij.
    /// </summary>
    [RelayCommand]
    private async Task KoppelInstallateurAsync()
    {
        var code = InstallateurCode.Trim();
        if (code.Length == 0) return;

        KoppelFout = null;
        KoppelBezig = true;
        try
        {
            await _api.KoppelInstallateurAsync(code);
            InstallateurCode = string.Empty;
            await LoadAsync();
        }
        catch (ApiException ex)
        {
            KoppelFout = ex.Message;
        }
        finally
        {
            KoppelBezig = false;
        }
    }

    /// <summary>
    /// De installateur eraf halen. Alleen het meekijken uitzetten is niet genoeg bij een verhuizing of
    /// een ruzie: dan blijft die naam in de app staan en komt hij terug zodra het vinkje weer aangaat.
    /// </summary>
    [RelayCommand]
    private async Task OntkoppelInstallateurAsync()
    {
        var zeker = await ConfirmAsync(
            Taal.T("meer.installateur-loskoppelen"),
            Taal.T("meer.weet-je-het-zeker-loskoppelen"),
            Taal.T("meer.installateur-loskoppelen"));
        if (!zeker) return;

        KoppelBezig = true;
        try
        {
            await _api.OntkoppelInstallateurAsync();
            await LoadAsync();
        }
        catch (ApiException ex)
        {
            KoppelFout = ex.Message;
        }
        finally
        {
            KoppelBezig = false;
        }
    }

    partial void OnInstallerAccessChanged(bool value)
    {
        if (_syncingAccess) return;
        _ = SaveInstallerAccessAsync(value);
    }

    private async Task SaveInstallerAccessAsync(bool granted)
    {
        try
        {
            var saved = await _api.SetInstallerAccessAsync(granted);
            if (saved.Granted != InstallerAccess)
            {
                _syncingAccess = true;
                InstallerAccess = saved.Granted;
                _syncingAccess = false;
            }
        }
        catch (ApiException ex)
        {
            // Terugzetten zodat de schakelaar de echte stand toont.
            _syncingAccess = true;
            InstallerAccess = !granted;
            _syncingAccess = false;
            ErrorMessage = ex.Message;
        }
    }

    [RelayCommand]
    private async Task SaveTariffAsync()
    {
        ImportTariffError = ExportTariffError = FeedInCostError = null;

        if (!TryParseEur(ImportTariff, out var import) || import <= 0 || import > 2)
            ImportTariffError = Taal.T("meer.tarief-tussen");
        if (!TryParseEur(ExportTariff, out var export) || export < 0 || export > 2)
            ExportTariffError = Taal.T("meer.vergoeding-tussen");
        if (!TryParseEur(FeedInCost, out var feedIn) || feedIn < 0 || feedIn > 1)
            FeedInCostError = Taal.T("meer.terugleverkosten-tussen");
        if (HasImportTariffError || HasExportTariffError || HasFeedInCostError) return;

        IsSavingTariff = true;
        try
        {
            var saved = await _api.UpdateTariffAsync(new TariffDto(import, export, IsDynamic, DateOnly.FromDateTime(DateTime.Today), FeedInCostEur: feedIn));
            ImportTariff = saved.ImportTariffEur.ToString("0.00", Nl);
            ExportTariff = saved.ExportTariffEur.ToString("0.00", Nl);
            FeedInCost = (saved.FeedInCostEur ?? 0m).ToString("0.000", Nl);
            TariffSavedText = Taal.T("meer.tarief-opgeslagen");
        }
        catch (ApiException ex)
        {
            ImportTariffError = ex.Message;
            if (ex.IsUnauthorized) await _auth.LogoutAsync();
        }
        finally
        {
            IsSavingTariff = false;
        }
    }

    [RelayCommand]
    private async Task CallInstallerAsync()
    {
        if (string.IsNullOrWhiteSpace(InstallerPhone)) return;
        try
        {
            if (PhoneDialer.Default.IsSupported)
                PhoneDialer.Default.Open(InstallerPhone);
            else
                await Clipboard.Default.SetTextAsync(InstallerPhone);
        }
        catch
        {
            await ShowAlertAsync(Taal.T("meer.bellen-lukt-niet"), string.Format(Taal.T("meer.bel-zelf"), InstallerPhone));
        }
    }

    [RelayCommand]
    private async Task RequestQuoteAsync()
    {
        var url = Installer?.QuoteUrl;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            await ShowAlertAsync(Taal.T("meer.offerte"), string.Format(Taal.T("meer.neem-contact-op-voor-offerte"), InstallerName));
            return;
        }
        try
        {
            await Browser.Default.OpenAsync(uri, BrowserLaunchMode.SystemPreferred);
        }
        catch
        {
            await ShowAlertAsync(Taal.T("meer.openen-lukt-niet"), Taal.T("meer.offertepagina-niet-geopend"));
        }
    }

    [RelayCommand]
    private async Task LogoutAsync()
    {
        var confirmed = await ConfirmAsync(Taal.T("meer.uitloggen-vraag"),
            Taal.T("meer.uitloggen-uitleg"), Taal.T("meer.uitloggen"));
        if (!confirmed) return;
        await _auth.LogoutAsync(); // meldt ook het toestel af voor push
    }

    private static bool TryParseEur(string? text, out decimal value)
    {
        var cleaned = (text ?? "").Replace("€", "").Trim().Replace(',', '.');
        return decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }
}
