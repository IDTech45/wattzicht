using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Widget;
using Wattzicht.App.Services;
using Wattzicht.Shared;

namespace Wattzicht.App;

/// <summary>
/// De widget op het beginscherm: wat je vandaag opwekte en bespaarde, en wat er nu gebeurt.
///
/// Android roept hem elk half uur aan, ook als de app dicht is, en het beginscherm van de app doet dat bij elke
/// verversing, zodat die twee elkaar niet tegenspreken.
/// </summary>
[BroadcastReceiver(Name = "nl.wattzicht.app.WidgetVandaag", Label = "Wattzicht vandaag", Exported = true)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_vandaag_info")]
public sealed class WidgetVandaag : AppWidgetProvider
{
    public override void OnUpdate(Context? context, AppWidgetManager? manager, int[]? ids)
    {
        if (context is null || ids is null or { Length: 0 }) return;

        // Android geeft een ontvanger een paar tellen; met GoAsync mag het ophalen van de cijfers daarbuiten vallen.
        var wacht = GoAsync();
        _ = Task.Run(async () =>
        {
            try
            {
                await HaalEnZetAsync(context);
            }
            catch (Exception)
            {
                // Geen verbinding: dan blijft staan wat er stond, met het tijdstip van die meting erbij.
            }
            finally
            {
                wacht?.Finish();
            }
        });
    }

    internal static async Task HaalEnZetAsync(Context context)
    {
        if (Ids(context) is { Length: 0 }) return;

        var diensten = IPlatformApplication.Current?.Services;
        if (diensten?.GetService<TokenStore>() is not { } sleutels || diensten.GetService<ApiClient>() is not { } api) return;

        if (string.IsNullOrEmpty(await sleutels.GetTokenAsync()))
        {
            ZetMelding(context, "widget.inloggen");
            return;
        }

        try
        {
            using var tijd = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            Zet(context, WidgetTekst.Van(await api.WidgetAsync(tijd.Token), Taal.Code, DateTimeOffset.Now));
        }
        catch (ApiException ex) when ((int?)ex.StatusCode == 402)
        {
            ZetMelding(context, "widget.plus");
        }
    }

    /// <summary>Geen cijfers maar een zin: inloggen, of dat hij bij Plus hoort.</summary>
    internal static void ZetMelding(Context context, string sleutel) => Zet(context, new WidgetTekst("–", "–", Taal.T(sleutel)));

    private static int[] Ids(Context context) =>
        AppWidgetManager.GetInstance(context)?.GetAppWidgetIds(
            new ComponentName(context, Java.Lang.Class.FromType(typeof(WidgetVandaag)))) ?? [];

    private static void Zet(Context context, WidgetTekst tekst)
    {
        var ids = Ids(context);
        if (ids.Length == 0) return;

        var beeld = new RemoteViews(context.PackageName, Resource.Layout.widget_vandaag);
        beeld.SetTextViewText(Resource.Id.widget_opgewekt_kop, Taal.T("widget.opgewekt"));
        beeld.SetTextViewText(Resource.Id.widget_bespaard_kop, Taal.T("widget.bespaard"));
        beeld.SetTextViewText(Resource.Id.widget_opgewekt, tekst.Opgewekt);
        beeld.SetTextViewText(Resource.Id.widget_bespaard, tekst.Bespaard);
        beeld.SetTextViewText(Resource.Id.widget_nu, tekst.Nu);

        var openen = new Intent(context, typeof(MainActivity));
        beeld.SetOnClickPendingIntent(Resource.Id.widget_vlak,
            PendingIntent.GetActivity(context, 0, openen, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent));

        AppWidgetManager.GetInstance(context)?.UpdateAppWidget(ids, beeld);
    }
}
