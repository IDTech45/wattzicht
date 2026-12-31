using Wattzicht.Shared.Taal;

namespace Wattzicht.Shared;

/// <summary>
/// Wat er op de widget op het beginscherm van de telefoon staat. Hier en niet in de app, zodat de regels
/// getest kunnen worden: een widget staat er de hele dag, dus een oud of verzonnen getal valt daar het meest op.
/// </summary>
/// <param name="Opgewekt">Wat de panelen vandaag maakten, of een streepje.</param>
/// <param name="Bespaard">Wat dat vandaag scheelde, of een streepje.</param>
/// <param name="Nu">Wat er nu gebeurt, of wanneer er voor het laatst gemeten is.</param>
public sealed record WidgetTekst(string Opgewekt, string Bespaard, string Nu)
{
    /// <summary>Ouder dan dit is geen "nu" meer.</summary>
    public static readonly TimeSpan NogNu = TimeSpan.FromMinutes(20);

    private const string Onbekend = "–";
    private const double Merkbaar = 50;

    public static WidgetTekst Van(DashboardDto dashboard, string taal, DateTimeOffset nu)
    {
        var teksten = Teksten.Voor(taal);
        var cultuur = Teksten.Cultuur(taal);
        string Kw(double watt) => (Math.Abs(watt) / 1000).ToString("0.0", cultuur) + " kW";

        if (dashboard.Live?.UpdatedAt is not { } gemeten)
        {
            return new WidgetTekst(Onbekend, Onbekend, teksten["home.nog-geen-meting"]);
        }

        // Een dagtotaal van gisteren is geen dagtotaal van vandaag: heeft er vandaag nog niets gemeten, dan een streepje.
        var vandaagGemeten = gemeten.ToLocalTime().Date == nu.ToLocalTime().Date;
        var opgewekt = vandaagGemeten ? dashboard.Today.PvKwh.ToString("0.0", cultuur) + " kWh" : Onbekend;
        var bespaard = vandaagGemeten ? "€ " + dashboard.Today.SavedEur.ToString("N2", cultuur) : Onbekend;

        if (nu - gemeten > NogNu)
        {
            var moment = gemeten.ToLocalTime().ToString(vandaagGemeten ? "HH:mm" : "d MMM HH:mm", cultuur);
            return new WidgetTekst(opgewekt, bespaard, string.Format(teksten["widget.laatst"], moment));
        }

        // Minder dan vijftig watt rondt af op 0,0 en dat leest als een storing; 's avonds is er gewoon geen zon.
        var zin = dashboard.Live.PvPowerW >= Merkbaar
            ? string.Format(teksten["widget.zon"], Kw(dashboard.Live.PvPowerW))
            : teksten["widget.geen-zon"];
        if (dashboard.Live.HasGridData && Math.Abs(dashboard.Live.GridPowerW) >= Merkbaar)
        {
            var sleutel = dashboard.Live.GridPowerW > 0 ? "widget.afname" : "widget.teruglevering";
            zin += ", " + string.Format(teksten[sleutel], Kw(dashboard.Live.GridPowerW));
        }

        return new WidgetTekst(opgewekt, bespaard, zin);
    }
}
