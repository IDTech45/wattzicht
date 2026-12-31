namespace Wattzicht.App.Services;

/// <summary>De widget op het beginscherm van de telefoon. Alleen Android heeft er een.</summary>
public static class Widget
{
    /// <summary>Verse cijfers op de widget, als die er staat.</summary>
    public static void Ververs() => Probeer(async () =>
    {
#if ANDROID
        await WidgetVandaag.HaalEnZetAsync(global::Android.App.Application.Context);
#else
        await Task.CompletedTask;
#endif
    });

    /// <summary>Na het uitloggen horen de cijfers van deze woning niet meer op het beginscherm.</summary>
    public static void Leegmaken() => Probeer(() =>
    {
#if ANDROID
        WidgetVandaag.ZetMelding(global::Android.App.Application.Context, "widget.inloggen");
#endif
        return Task.CompletedTask;
    });

    private static async void Probeer(Func<Task> werk)
    {
        try
        {
            await werk();
        }
        catch (Exception)
        {
            // Een widget die niet wil mag de app niet omgooien.
        }
    }
}
