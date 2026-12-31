using Microsoft.Extensions.Logging;
using Wattzicht.App.Pages;
using Wattzicht.App.Services;
using Wattzicht.App.ViewModels;

namespace Wattzicht.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                // Zelfde fonts als LaadCash; zie docs/DESIGN-TOKENS.md. Instrument Sans en Bricolage
                // Grotesque bestaan bij Google Fonts alleen als variabele font, dus de gewichten zijn
                // met fontTools uitgesneden. Licentie: SIL OFL 1.1, zie Resources/Fonts/OFL.txt.
                fonts.AddFont("InstrumentSans-Regular.ttf", "Text");
                fonts.AddFont("InstrumentSans-Medium.ttf", "TextMedium");
                fonts.AddFont("InstrumentSans-SemiBold.ttf", "TextSemi");
                fonts.AddFont("BricolageGrotesque-SemiBold.ttf", "Display");
                fonts.AddFont("BricolageGrotesque-Bold.ttf", "DisplayBold");

                // Cijfers in mono: in een lijst met bedragen staan de cijfers dan onder elkaar, en een
                // getal dat van 9,99 naar 10,01 gaat laat de regel niet verspringen.
                fonts.AddFont("IBMPlexMono-Regular.ttf", "Mono");
                fonts.AddFont("IBMPlexMono-Medium.ttf", "MonoMedium");
            });

#if ANDROID
        // Het thema van Android zet elke knop in hoofdletters. Op de iPhone en de website staan ze gewoon in
        // kleine letters, en "NOG GEEN ACCOUNT? MAAK ER EEN AAN" leest als geschreeuw.
        Microsoft.Maui.Handlers.ButtonHandler.Mapper.AppendToMapping("GeenHoofdletters",
            (handler, _) => handler.PlatformView.SetAllCaps(false));
#endif

        // ---- Services ----
        builder.Services.AddSingleton<TokenStore>();

        // Inloggen met Google of Apple. Per platform een eigen uitvoering; waar niets voor gebouwd
        // is komt de lege variant en blijven die knoppen gewoon weg.
#if ANDROID
        builder.Services.AddSingleton<ISocialeLogin, Wattzicht.App.Platforms.Android.GoogleLoginAndroid>();
#elif IOS
        builder.Services.AddSingleton<ISocialeLogin, Wattzicht.App.Platforms.iOS.SocialeLoginIos>();
#else
        builder.Services.AddSingleton<ISocialeLogin, GeenSocialeLogin>();
#endif
        builder.Services.AddSingleton(_ => new HttpClient
        {
            BaseAddress = new Uri(AppConfig.ApiBaseUrl),
            Timeout = TimeSpan.FromSeconds(20)
        });
        builder.Services.AddSingleton<ApiClient>();
        builder.Services.AddSingleton<AuthService>();
        // Leest de P1-meter op het thuisnetwerk uit; heeft zijn eigen client met een korte tijdslimiet.
        builder.Services.AddSingleton<LokaleMeter>();
        builder.Services.AddSingleton<ApparaatZoeker>();
        builder.Services.AddSingleton<PushService>();

        // ---- ViewModels ----
        builder.Services.AddTransient<LoginViewModel>();
        builder.Services.AddTransient<DashboardViewModel>();
        // Eén viewmodel voor de twee tabbladen van de installateur: overzicht en woningenlijst delen
        // dezelfde gegevens, en twee keer hetzelfde ophalen is twee keer wachten.
        builder.Services.AddSingleton<InstallateurViewModel>();
        builder.Services.AddTransient<InstallateurWoningViewModel>();
        builder.Services.AddTransient<DevicesViewModel>();
        builder.Services.AddTransient<ConnectDeviceViewModel>();
        builder.Services.AddTransient<AlertsViewModel>();
        builder.Services.AddTransient<PanelsViewModel>();
        builder.Services.AddTransient<EnphaseSleutelViewModel>();
        builder.Services.AddTransient<FeedbackViewModel>();
        builder.Services.AddTransient<HuishoudenViewModel>();
        builder.Services.AddTransient<SavingsViewModel>();
        builder.Services.AddTransient<AdviceViewModel>();
        builder.Services.AddTransient<InzichtViewModel>();
        builder.Services.AddTransient<SettingsViewModel>();

        // ---- Pages ----
        builder.Services.AddTransient<LoginPage>();
        builder.Services.AddTransient<DashboardPage>();
        builder.Services.AddTransient<InstallateurPage>();
        builder.Services.AddTransient<InstallateurWoningenPage>();
        builder.Services.AddTransient<InstallateurWoningPage>();
        builder.Services.AddTransient<DevicesPage>();
        builder.Services.AddTransient<ConnectDevicePage>();
        builder.Services.AddTransient<MaandOpgavePage>();
        builder.Services.AddTransient<MaandOpgaveViewModel>();
        builder.Services.AddSingleton<HistorieInlezer>();
        builder.Services.AddTransient<AlertsPage>();
        builder.Services.AddTransient<PanelsPage>();
        builder.Services.AddTransient<EnphaseSleutelPage>();
        builder.Services.AddTransient<FeedbackPage>();
        builder.Services.AddTransient<HuishoudenPage>();
        builder.Services.AddTransient<StartPage>();
        builder.Services.AddTransient<SavingsPage>();
        builder.Services.AddTransient<AdvicePage>();
        builder.Services.AddTransient<InzichtPage>();
        builder.Services.AddTransient<SettingsPage>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
