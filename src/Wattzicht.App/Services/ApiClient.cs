using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wattzicht.Shared;

namespace Wattzicht.App.Services;

/// <summary>
/// Getypte client voor de Wattzicht-API (zie docs/ARCHITECTUUR.md: auth, devices, dashboard, installer).
/// Zet automatisch de Bearer-header en vertaalt fouten naar <see cref="ApiException"/>.
/// </summary>
public sealed class ApiClient
{
    private readonly HttpClient _http;
    private readonly TokenStore _tokens;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public ApiClient(HttpClient http, TokenStore tokens)
    {
        _http = http;
        _tokens = tokens;
    }

    // ---------- Auth ----------

    public Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default) =>
        PostAsync<LoginRequest, AuthResponse>("/auth/login", request, authenticated: false, ct);

    public Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct = default) =>
        PostAsync<RegisterRequest, AuthResponse>("/auth/register", request, authenticated: false, ct);

    public Task<AuthResponse> ExternalLoginAsync(ExternalLoginRequest request, CancellationToken ct = default) =>
        PostAsync<ExternalLoginRequest, AuthResponse>("/auth/external", request, authenticated: false, ct);

    /// <summary>
    /// Welke inlogknoppen de server aan heeft staan.
    ///
    /// Gaat er iets mis, dan geeft dit een lege lijst en blijven de knoppen weg. Een knop die het
    /// niet doet is vervelender dan geen knop: je tikt erop, er gebeurt niets, en je weet niet of het
    /// aan jou ligt.
    /// </summary>
    /// <summary>
    /// Welke inlogmanieren de server aanbiedt. <c>null</c> betekent dat we het niet konden vragen,
    /// en dat is iets anders dan een leeg antwoord: bij "niet gevraagd" mag de aanroeper zelf iets
    /// verstandigs doen, bij een leeg antwoord staat er bij de server echt niets ingesteld.
    ///
    /// Dat onderscheid ontbrak, en dan verdwenen de Google- en Apple-knoppen bij de eerste de beste
    /// hapering: het loginscherm vraagt dit op bij het openen, en een netwerk dat net na het starten
    /// nog niet klaar is leverde een lege lijst op die als "server biedt niets aan" werd gelezen.
    /// </summary>
    public async Task<IReadOnlyList<string>?> ProvidersAsync(CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, Relative("/auth/providers"));
            return await SendAsync<List<string>>(req, ct);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public Task<AuthResponse> RefreshAsync(CancellationToken ct = default) =>
        PostAsync<object?, AuthResponse>("/auth/refresh", null, authenticated: true, ct);

    public Task<HouseholdDto> GetHouseholdAsync(CancellationToken ct = default) =>
        GetAsync<HouseholdDto>("/household", ct);

    // ---------- Dashboard ----------

    public Task<DashboardDto> GetDashboardAsync(CancellationToken ct = default) =>
        GetAsync<DashboardDto>("/dashboard", ct);

    /// <summary>Dezelfde cijfers voor de widget; de server zegt nee (402) als die niet bij het abonnement hoort.</summary>
    public Task<DashboardDto> WidgetAsync(CancellationToken ct = default) =>
        GetAsync<DashboardDto>("/dashboard/widget", ct);

    public Task<LiveSnapshotDto> GetLiveAsync(CancellationToken ct = default) =>
        GetAsync<LiveSnapshotDto>("/dashboard/live", ct);

    public Task<IReadOnlyList<AlertDto>> GetAlertsAsync(CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<AlertDto>>("/dashboard/alerts", ct);

    /// <summary>Dagelijkse samenvattingen (inclusief) tussen twee datums.</summary>
    public Task<IReadOnlyList<DailySummaryDto>> GetDailySummariesAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<DailySummaryDto>>($"/dashboard/summaries?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}", ct);

    // ---------- Devices ----------

    public Task<IReadOnlyList<DeviceDto>> GetDevicesAsync(CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<DeviceDto>>("/devices", ct);

    /// <summary>
    /// Het adres waar de bewoner bij Enphase toestemming geeft, met het kaartje van deze woning erin.
    ///
    /// Enphase keert alleen terug op een webadres, dus de app kan die toestemming niet zelf opvangen.
    /// Het kaartje lost dat op: onze terugkeerpagina ziet daaraan bij welke woning het hoort en maakt
    /// de koppeling af, zonder dat er iemand op de website hoeft in te loggen.
    /// </summary>
    /// <summary>De eigen maandopgave van een jaar.</summary>
    public Task<MaandOpgaveJaarDto> MaandOpgaveAsync(int jaar, CancellationToken ct = default) =>
        GetAsync<MaandOpgaveJaarDto>($"/historie/maanden?jaar={jaar}", ct);

    public Task<MaandOpgaveJaarDto> MaandOpgaveOpslaanAsync(MaandOpgaveRequest request, CancellationToken ct = default) =>
        PutAsync<MaandOpgaveRequest, MaandOpgaveJaarDto>("/historie/maanden", request, ct);

    public Task<EnphaseAuthorizeUrlDto> EnphaseAdresAsync(CancellationToken ct = default) =>
        GetAsync<EnphaseAuthorizeUrlDto>("/connectors/enphase/authorize-url", ct);

    /// <summary>
    /// Wat het Enphase-abonnement van deze woning werkelijk vrijgeeft, per adres met de statuscode.
    ///
    /// Het gratis plan weigert de dagreeks, en van buitenaf is dat niet te onderscheiden van een
    /// verlopen toestemming. Daarom vraag je het gewoon na in plaats van te gokken; vier aanroepen
    /// bij Enphase, dus bedoeld om één keer op te vragen en niet bij elk scherm.
    /// </summary>
    public Task<List<string>> EnphaseDiagnoseAsync(CancellationToken ct = default) =>
        GetAsync<List<string>>("/connectors/enphase/diagnose", ct);

    public Task<IReadOnlyList<DeviceDto>> ConnectDeviceAsync(ConnectDeviceRequest request, CancellationToken ct = default) =>
        PostAsync<ConnectDeviceRequest, IReadOnlyList<DeviceDto>>("/devices", request, authenticated: true, ct);

    /// <summary>
    /// Een meting doorsturen die de app zelf op het thuisnetwerk ophaalde, zoals van een P1-meter.
    /// Het antwoord van het kastje gaat onvertaald mee; de server doet de omzetting.
    /// </summary>
    public Task StuurLokaleMetingAsync(Guid deviceId, LocalReadingRequest meting, CancellationToken ct = default) =>
        PostNoContentAsync($"/devices/{deviceId}/readings", meting, ct);

    public Task DeleteDeviceAsync(Guid deviceId, CancellationToken ct = default) =>
        DeleteAsync($"/devices/{deviceId}", ct);

    // ---------- Pushmeldingen ----------

    public Task RegisterPushDeviceAsync(RegisterPushDeviceRequest request, CancellationToken ct = default) =>
        PostNoContentAsync("/push/devices", request, ct);

    public Task UnregisterPushDeviceAsync(string token, CancellationToken ct = default) =>
        DeleteAsync($"/push/devices?token={Uri.EscapeDataString(token)}", ct);

    public Task<NotificationSettingsDto> GetNotificationSettingsAsync(CancellationToken ct = default) =>
        GetAsync<NotificationSettingsDto>("/push/settings", ct);

    public Task<NotificationSettingsDto> SetNotificationSettingsAsync(NotificationSettingsDto settings, CancellationToken ct = default) =>
        PutAsync<NotificationSettingsDto, NotificationSettingsDto>("/push/settings", settings, ct);

    // ---------- Proefwoning ----------

    /// <summary>
    /// Zon, batterij, laadpaal en slimme meter neerzetten met twee maanden geschiedenis, zodat elk scherm
    /// iets laat zien zonder dat er een apparaat in huis hangt.
    /// </summary>
    public Task<ProefwoningDto> ProefwoningAanAsync(CancellationToken ct = default) =>
        PostAsync<object, ProefwoningDto>("/devices/proefwoning", null, authenticated: true, ct);

    /// <summary>De proefopstelling en de verzonnen dagen weer weghalen.</summary>
    public Task<ProefwoningDto> ProefwoningUitAsync(CancellationToken ct = default) =>
        DeleteAsync<ProefwoningDto>("/devices/proefwoning", ct);

    // ---------- Installateur: zijn eigen woningen ----------

    /// <summary>
    /// Het overzicht van de installateur: zijn woningen met status en de tellers erboven.
    ///
    /// Alleen een account met de rol installateur komt hier langs; de server kijkt naar het token en
    /// geeft nooit meer dan de woningen van zijn eigen bedrijf die inzage hebben gegeven.
    /// </summary>
    public Task<InstallerOverviewDto> GetInstallerOverviewAsync(CancellationToken ct = default) =>
        GetAsync<InstallerOverviewDto>("/installer/overview", ct);

    /// <summary>Welke installaties aandacht nodig hebben: stil of te weinig opbrengst.</summary>
    public Task<IReadOnlyList<AandachtDto>> GetInstallerAandachtAsync(CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<AandachtDto>>("/installer/attention", ct);

    public Task<InstallerHouseholdDetailDto> GetInstallerHouseholdAsync(Guid id, CancellationToken ct = default) =>
        GetAsync<InstallerHouseholdDetailDto>($"/installer/households/{id}", ct);

    // ---------- Meekijken door installateur ----------

    public Task<InstallerAccessDto> GetInstallerAccessAsync(CancellationToken ct = default) =>
        GetAsync<InstallerAccessDto>("/household/installer-access", ct);

    /// <summary>
    /// De woning aan een installateur koppelen met zijn code. Dat kon alleen bij het aanmelden; wie zich
    /// zelf aanmeldde en later panelen liet leggen kwam er daarna niet meer bij.
    /// </summary>
    public Task<InstallerAccessDto> KoppelInstallateurAsync(string code, CancellationToken ct = default) =>
        PutAsync<KoppelInstallateurRequest, InstallerAccessDto>("/household/installer", new KoppelInstallateurRequest(code), ct);

    /// <summary>De installateur eraf halen; de woning hoort daarna bij niemand.</summary>
    public Task<InstallerAccessDto> OntkoppelInstallateurAsync(CancellationToken ct = default) =>
        DeleteAsync<InstallerAccessDto>("/household/installer", ct);

    public Task<InstallerAccessDto> SetInstallerAccessAsync(bool granted, CancellationToken ct = default) =>
        PutAsync<UpdateInstallerAccessRequest, InstallerAccessDto>("/household/installer-access", new UpdateInstallerAccessRequest(granted), ct);

    public Task<IReadOnlyList<AccessLogEntryDto>> GetAccessLogAsync(CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<AccessLogEntryDto>>("/household/access-log", ct);

    // ---------- Slim sturen ----------

    public Task<SustainabilityDto> GetSustainabilityAsync(CancellationToken ct = default) =>
        GetAsync<SustainabilityDto>("/sustainability", ct);

    public Task<FeedInDto> GetFeedInAsync(CancellationToken ct = default) =>
        GetAsync<FeedInDto>("/feed-in", ct);

    public Task<AdviceDto> GetAdviceAsync(CancellationToken ct = default) =>
        GetAsync<AdviceDto>("/advice", ct);

    // ---------- Energieadviseur ----------

    public Task<CoachDto> CoachAsync(CancellationToken ct = default) =>
        GetAsync<CoachDto>("/insights/coach", ct);

    public Task<TotaalDto> TotaalAsync(CancellationToken ct = default) =>
        GetAsync<TotaalDto>("/insights/total", ct);

    public Task<MaandrapportDto> MaandrapportAsync(int jaar, int maand, CancellationToken ct = default) =>
        GetAsync<MaandrapportDto>($"/insights/month?year={jaar}&month={maand}", ct);

    public Task<BatterijSimulatieDto> BatterijSimulatieAsync(double kwh, decimal? prijs, CancellationToken ct = default)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return GetAsync<BatterijSimulatieDto>(
            $"/insights/battery?kwh={kwh.ToString(inv)}" + (prijs is { } p ? $"&price={p.ToString(inv)}" : string.Empty), ct);
    }

    public Task<ContractVergelijkingDto> ContractVergelijkingAsync(CancellationToken ct = default) =>
        GetAsync<ContractVergelijkingDto>("/insights/contract", ct);

    public Task<WoningVergelijkingDto> WoningVergelijkingAsync(CancellationToken ct = default) =>
        GetAsync<WoningVergelijkingDto>("/insights/compare", ct);

    /// <summary>De coach voor het startscherm; null als hij even niet antwoordt, want het scherm moet gewoon laden.</summary>
    public async Task<CoachDto?> ProbeerCoachAsync(CancellationToken ct = default)
    {
        try
        {
            return await CoachAsync(ct);
        }
        catch (ApiException ex) when (!ex.IsUnauthorized)
        {
            return null;
        }
    }

    /// <summary>
    /// De tip van vandaag voor de kaart op het startscherm. Geeft null als er niets te melden valt;
    /// de server stuurt dan 204, en dan blijft de kaart weg in plaats van iets algemeens te zeggen.
    /// </summary>
    public async Task<DayTipDto?> GetDayTipAsync(CancellationToken ct = default)
    {
        try
        {
            return await GetAsync<DayTipDto?>("/today", ct);
        }
        catch (ApiException ex) when (!ex.IsUnauthorized)
        {
            // Geen tip is geen storing; het startscherm moet gewoon laden.
            return null;
        }
    }

    /// <summary>
    /// Het weer van vandaag en morgen voor het beginscherm.
    ///
    /// Geeft null als de server 204 stuurt: dan kennen we de plaats van de woning niet, of de
    /// weerdienst gaf niets. De kaart blijft dan weg. Een weerkaart met nul graden en bewolkt is
    /// erger dan geen weerkaart.
    /// </summary>
    public async Task<WeerDto?> WeerAsync(CancellationToken ct = default)
    {
        try
        {
            return await GetAsync<WeerDto?>("/weather", ct);
        }
        catch (ApiException ex) when (!ex.IsUnauthorized)
        {
            return null;
        }
    }

    /// <summary>
    /// Wanneer de auto laden het voordeligst is. De planner weegt de uurprijs tegen de zon die op het
    /// eigen dak wordt verwacht; een kilowattuur van je eigen panelen kost alleen de
    /// terugleververgoeding die je misloopt.
    /// </summary>
    public Task<ChargePlanDto> GetChargePlanAsync(double kwh, DateTimeOffset klaarOm, CancellationToken ct = default) =>
        GetAsync<ChargePlanDto>(
            $"/charge-plan?kwh={kwh.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
            + $"&by={Uri.EscapeDataString(klaarOm.ToString("O"))}", ct);

    // ---------- Tarief & installateur ----------

    public Task<TariffDto> GetTariffAsync(CancellationToken ct = default) =>
        GetAsync<TariffDto>("/tariff", ct);

    public Task<TariffDto> UpdateTariffAsync(TariffDto tariff, CancellationToken ct = default) =>
        PutAsync<TariffDto, TariffDto>("/tariff", tariff, ct);

    public Task<InstallerBrandingDto> GetInstallerAsync(CancellationToken ct = default) =>
        GetAsync<InstallerBrandingDto>("/installer", ct);

    /// <summary>
    /// Stuurt op wat iemand beter vindt kunnen.
    ///
    /// Scherm, versie en platform vullen we hier in en niet in het formulier. De bewoner hoeft niet
    /// uit te leggen waar hij was; zonder dat is de helft van de feedback niet na te lopen.
    /// </summary>
    public Task<object?> FeedbackAsync(FeedbackRequest request, CancellationToken ct = default) =>
        PostAsync<FeedbackRequest, object?>("/feedback", request, authenticated: true, ct);

    /// <summary>De ingelogde gebruiker, met onder meer of zijn e-mailadres bevestigd is.</summary>
    public Task<MeDto> GetMeAsync(CancellationToken ct = default) =>
        GetAsync<MeDto>("/me", ct);

    /// <summary>
    /// Vraagt om een nieuwe bevestigingsmail. Geeft false als er net al een mail is verstuurd.
    /// </summary>
    public async Task<bool> BevestigingsmailOpnieuwAsync(CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, Relative("/auth/verify/resend"));
        await AuthorizeAsync(req);
        using var antwoord = await _http.SendAsync(req, ct);

        if (antwoord.StatusCode == System.Net.HttpStatusCode.TooManyRequests) return false;
        if (!antwoord.IsSuccessStatusCode)
        {
            throw new ApiException(Taal.T("fout.serverfout"), antwoord.StatusCode);
        }

        return true;
    }

    // ---------- Huishoudleden ----------

    public Task<HuishoudenLedenDto> HuishoudenLedenAsync(CancellationToken ct = default) =>
        GetAsync<HuishoudenLedenDto>("/household/members", ct);

    /// <summary>Een nieuwe uitnodigingscode; de vorige werkt daarna niet meer.</summary>
    public Task<UitnodigingDto> UitnodigingMakenAsync(CancellationToken ct = default) =>
        PostAsync<object, UitnodigingDto>("/household/invites", null, authenticated: true, ct);

    /// <summary>Deelnemen aan het huishouden van iemand anders. Het antwoord bevat een nieuw token.</summary>
    public Task<AuthResponse> UitnodigingAccepterenAsync(string code, CancellationToken ct = default) =>
        PostAsync<UitnodigingAccepterenRequest, AuthResponse>(
            "/household/invites/accept", new UitnodigingAccepterenRequest(code), authenticated: true, ct);

    public Task LidVerwijderenAsync(Guid userId, CancellationToken ct = default) =>
        DeleteAsync($"/household/members/{userId}", ct);

    /// <summary>Het huishouden verlaten en een eigen lege woning krijgen. Het antwoord bevat een nieuw token.</summary>
    public Task<AuthResponse> HuishoudenVerlatenAsync(CancellationToken ct = default) =>
        PostAsync<object, AuthResponse>("/household/leave", null, authenticated: true, ct);

    /// <summary>Verwijdert het eigen huishouden met alles wat eraan hangt. Onomkeerbaar.</summary>
    public async Task VerwijderHuishoudenAsync(CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Delete, Relative("/household"));
        await AuthorizeAsync(req);
        using var antwoord = await _http.SendAsync(req, ct);
        if (!antwoord.IsSuccessStatusCode)
        {
            throw new ApiException(Taal.T("fout.verwijderen-mislukt"), antwoord.StatusCode);
        }
    }

    /// <summary>
    /// Stuurt een export uit het portaal van de fabrikant naar de server, die er dagtotalen van maakt.
    ///
    /// Het bestand gaat zoals het is de deur uit. Hier parsen zou betekenen dat een telefoon die een
    /// half jaar niet is bijgewerkt een ander resultaat geeft dan de server, en dat is precies het
    /// soort verschil dat niemand terugvindt.
    /// </summary>
    public async Task<HistorieImportDto> ImporteerHistorieAsync(
        Stream bestand, string bestandsnaam, CancellationToken ct = default)
    {
        using var inhoud = new MultipartFormDataContent();
        using var deel = new StreamContent(bestand);
        deel.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/csv");
        inhoud.Add(deel, "bestand", bestandsnaam);

        using var req = new HttpRequestMessage(HttpMethod.Post, Relative("/history/import")) { Content = inhoud };
        await AuthorizeAsync(req);
        return await SendAsync<HistorieImportDto>(req, ct);
    }

    /// <summary>
    /// Stuurt een energiecontract of jaarafrekening naar de server en krijgt de gevonden tarieven
    /// terug. Er wordt niets opgeslagen: de bewoner ziet eerst wat wij gelezen hebben.
    /// </summary>
    public async Task<TariefVoorstelDto> LeesTarievenAsync(
        Stream bestand, string bestandsnaam, string contentType, CancellationToken ct = default)
    {
        using var inhoud = new MultipartFormDataContent();
        using var deel = new StreamContent(bestand);
        deel.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        inhoud.Add(deel, "bestand", bestandsnaam);

        using var req = new HttpRequestMessage(HttpMethod.Post, Relative("/tariff/import")) { Content = inhoud };
        await AuthorizeAsync(req);
        return await SendAsync<TariefVoorstelDto>(req, ct);
    }

    /// <summary>Wat een thuisbatterij bij deze woning zou opleveren, uit de eigen gemeten dagen.</summary>
    public Task<BatterijAdviesDto> BatterijAdviesAsync(CancellationToken ct = default) =>
        GetAsync<BatterijAdviesDto>("/battery-advice", ct);

    /// <summary>De maandcijfers die uit overzichten van de leverancier zijn ingelezen.</summary>
    public Task<List<LeverancierMaandDto>> VerbruikVanLeverancierAsync(CancellationToken ct = default) =>
        GetAsync<List<LeverancierMaandDto>>("/usage", ct);

    /// <summary>Leest de kilowatturen per maand uit een overzicht van de leverancier.</summary>
    public async Task<VerbruikImportDto> LeesVerbruikAsync(
        Stream bestand, string bestandsnaam, string contentType, CancellationToken ct = default)
    {
        using var inhoud = new MultipartFormDataContent();
        using var deel = new StreamContent(bestand);
        deel.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        inhoud.Add(deel, "bestand", bestandsnaam);

        using var req = new HttpRequestMessage(HttpMethod.Post, Relative("/usage/import")) { Content = inhoud };
        await AuthorizeAsync(req);
        return await SendAsync<VerbruikImportDto>(req, ct);
    }

    /// <summary>
    /// Meldt dat er uit dit document niets te halen viel.
    ///
    /// Alleen de app weet dit: zij probeert hetzelfde bestand langs de tarieven en langs de
    /// maandcijfers. Pas als allebei niets opleveren is het een formaat dat wij nog niet kennen.
    /// </summary>
    public async Task MeldOnleesbaarAsync(
        Stream bestand, string bestandsnaam, string contentType, CancellationToken ct = default)
    {
        using var inhoud = new MultipartFormDataContent();
        using var deel = new StreamContent(bestand);
        deel.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        inhoud.Add(deel, "bestand", bestandsnaam);

        using var req = new HttpRequestMessage(HttpMethod.Post, Relative("/import/unreadable")) { Content = inhoud };
        await AuthorizeAsync(req);

        using var antwoord = await SendRawAsync(req, ct);
        await EnsureSuccessAsync(antwoord, ct);
    }

    /// <summary>Wat elk paneel afzonderlijk doet, zoals de omvormer het laatst meldde.</summary>
    public Task<PanelenDto> PanelenAsync(Guid deviceId, CancellationToken ct = default) =>
        GetAsync<PanelenDto>($"/devices/{deviceId}/panels", ct);

    /// <summary>Alle dagcijfers van deze woning als CSV.</summary>
    public async Task<string> ExportCsvAsync(CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Relative("/export"));
        await AuthorizeAsync(req);

        using var antwoord = await SendRawAsync(req, ct);
        await EnsureSuccessAsync(antwoord, ct);

        return await antwoord.Content.ReadAsStringAsync(ct);
    }

    /// <summary>Geeft een apparaat een eigen naam.</summary>
    public Task<DeviceDto> HernoemAsync(Guid apparaatId, string naam, CancellationToken ct = default) =>
        PutAsync<ApparaatHernoemenRequest, DeviceDto>($"/devices/{apparaatId}/naam", new ApparaatHernoemenRequest(naam), ct);

    /// <summary>Wijzigt het wachtwoord van de ingelogde gebruiker.</summary>
    /// <summary>Geeft een nieuw token terug: de server trekt bij een wachtwoordwijziging alle andere sessies in.</summary>
    public Task<AuthResponse> WachtwoordWijzigenAsync(string huidig, string nieuw, CancellationToken ct = default) =>
        PostAsync<WachtwoordWijzigenRequest, AuthResponse>("/auth/password", new WachtwoordWijzigenRequest(huidig, nieuw), authenticated: true, ct);

    /// <summary>Zet het starten en pauzeren van deze laadpaal aan of uit.</summary>
    public Task<DeviceDto> SturenToestaanAsync(Guid apparaatId, bool toestaan, CancellationToken ct = default) =>
        PutAsync<SturenRequest, DeviceDto>($"/devices/{apparaatId}/sturen", new SturenRequest(toestaan), ct);

    /// <summary>Start of pauzeert het laden van deze paal.</summary>
    public Task LaadopdrachtAsync(Guid apparaatId, bool start, CancellationToken ct = default) =>
        PostAsync<LaadopdrachtRequest, object>($"/devices/{apparaatId}/charge", new LaadopdrachtRequest(start), authenticated: true, ct);

    public Task<SlimLadenDto> SlimLadenAsync(Guid apparaatId, CancellationToken ct = default) =>
        GetAsync<SlimLadenDto>($"/devices/{apparaatId}/smart-charging", ct);

    public Task<SlimLadenDto> SlimLadenZettenAsync(Guid apparaatId, SlimLadenRequest verzoek, CancellationToken ct = default) =>
        PutAsync<SlimLadenRequest, SlimLadenDto>($"/devices/{apparaatId}/smart-charging", verzoek, ct);

    /// <summary>Laat de server de apparaten van deze woning nu uitlezen.</summary>
    public Task<UitleesResultaatDto> NuUitlezenAsync(CancellationToken ct = default) =>
        PostAsync<object, UitleesResultaatDto>("/devices/refresh", new { }, authenticated: true, ct);

    /// <summary>Werkt naam, plaats en piekvermogen van de woning bij.</summary>
    public Task<HouseholdDto> WoningBijwerkenAsync(UpdateHouseholdRequest verzoek, CancellationToken ct = default) =>
        PutAsync<UpdateHouseholdRequest, HouseholdDto>("/household", verzoek, ct);

    /// <summary>Een verse link om een bestaand LaadCash-account aan deze woning te hangen; een kwartier geldig.</summary>
    public Task<LaadcashKoppelLinkDto> LaadcashKoppelLinkAsync(CancellationToken ct = default) =>
        PostAsync<object, LaadcashKoppelLinkDto>("/laadcash/koppellink", new { }, authenticated: true, ct);

    /// <summary>Wat de app over LaadCash mag tonen voor deze woning.</summary>
    public Task<LaadcashPromoDto> LaadcashPromoAsync(CancellationToken ct = default) =>
        GetAsync<LaadcashPromoDto>("/laadcash/promo", ct);

    /// <summary>Legt vast dat de klant hem gezien of aangeklikt heeft.</summary>
    public Task LaadcashActieAsync(string kanaal, string actie, CancellationToken ct = default) =>
        PostAsync<object, object>("/laadcash/promo/action", new { channel = kanaal, action = actie }, authenticated: true, ct);

    // ---------- Intern ----------

    private async Task<T> GetAsync<T>(string path, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Relative(path));
        await AuthorizeAsync(req);
        return await SendAsync<T>(req, ct);
    }

    private async Task<TOut> PostAsync<TIn, TOut>(string path, TIn? body, bool authenticated, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, Relative(path));
        if (body is not null)
            req.Content = JsonContent.Create(body, options: JsonOptions);
        if (authenticated)
            await AuthorizeAsync(req);
        return await SendAsync<TOut>(req, ct);
    }

    private async Task<TOut> PutAsync<TIn, TOut>(string path, TIn body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Put, Relative(path))
        {
            Content = JsonContent.Create(body, options: JsonOptions)
        };
        await AuthorizeAsync(req);
        return await SendAsync<TOut>(req, ct);
    }

    private async Task PostNoContentAsync<TIn>(string path, TIn body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, Relative(path))
        {
            Content = JsonContent.Create(body, options: JsonOptions)
        };
        await AuthorizeAsync(req);
        using var res = await SendRawAsync(req, ct);
        await EnsureSuccessAsync(res, ct);
    }

    /// <summary>Verwijderen waarbij de server nog iets terugstuurt, zoals de nieuwe stand na ontkoppelen.</summary>
    private async Task<T> DeleteAsync<T>(string path, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Delete, Relative(path));
        await AuthorizeAsync(req);
        return await SendAsync<T>(req, ct);
    }

    private async Task DeleteAsync(string path, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Delete, Relative(path));
        await AuthorizeAsync(req);
        using var res = await SendRawAsync(req, ct);
        await EnsureSuccessAsync(res, ct);
    }

    private async Task AuthorizeAsync(HttpRequestMessage req)
    {
        var token = await _tokens.GetTokenAsync();
        if (!string.IsNullOrEmpty(token))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private async Task<T> SendAsync<T>(HttpRequestMessage req, CancellationToken ct)
    {
        using var res = await SendRawAsync(req, ct);
        await EnsureSuccessAsync(res, ct);

        if (res.StatusCode == HttpStatusCode.NoContent)
            return default!;

        try
        {
            var result = await res.Content.ReadFromJsonAsync<T>(JsonOptions, ct);
            return result ?? throw new ApiException(Taal.T("fout.leeg-antwoord"), res.StatusCode);
        }
        catch (JsonException ex)
        {
            throw new ApiException(Taal.T("fout.onverwacht-antwoord"), res.StatusCode, ex);
        }
    }

    private async Task<HttpResponseMessage> SendRawAsync(HttpRequestMessage req, CancellationToken ct)
    {
        // De gekozen taal gaat mee bij elk verzoek. Een deel van de tekst die de gebruiker ziet
        // wordt op de server opgebouwd met gemeten waarden (de tips, de dagtip, het laadplan); zonder
        // deze kop staat daar Nederlands onder een Turks scherm.
        if (!req.Headers.Contains("Accept-Language"))
        {
            req.Headers.Add("Accept-Language", Taal.Code);
        }

        try
        {
            return await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException ex)
        {
            throw new ApiException(Taal.T("fout.server-reageert-niet"), null, ex);
        }
        catch (HttpRequestException ex)
        {
            throw ApiException.Network(ex);
        }
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage res, CancellationToken ct)
    {
        if (res.IsSuccessStatusCode) return;

        string? serverMessage = null;
        try
        {
            var body = await res.Content.ReadAsStringAsync(ct);
            if (!string.IsNullOrWhiteSpace(body))
            {
                // ProblemDetails ("title"/"detail") of een platte { "message": "..." }
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String) serverMessage = d.GetString();
                    else if (root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String) serverMessage = m.GetString();
                    else if (root.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String) serverMessage = t.GetString();
                }
            }
        }
        catch
        {
            // Body is geen JSON: gebruik de standaardmelding.
        }

        throw ApiException.FromStatus(res.StatusCode, serverMessage);
    }

    /// <summary>
    /// Paden relatief aan de basis-URL maken. De API staat nu onder <c>https://api.wattzicht.nl/api/</c>;
    /// een pad met voorloop-slash zou dat <c>/api</c> overslaan.
    /// </summary>
    private static string Relative(string path) => path.TrimStart('/');
}
