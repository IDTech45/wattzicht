using System.Globalization;

namespace Wattzicht.App.Services;

/// <summary>
/// De eenmalige vraag of er iets beter kan.
///
/// Een knop in het menu is niet genoeg. Wie tevreden genoeg is om de app te blijven gebruiken gaat
/// uit zichzelf geen formulier zoeken, en juist die mensen zien de dingen die beter kunnen. Daarom
/// één keer de vraag stellen, op een moment dat iemand de app echt gebruikt heeft.
///
/// Drie regels waar dit op staat of valt:
///
/// Niet meteen. Na een week weet iemand wat hij van de app vindt; op dag één weet hij alleen dat
/// hij hem geïnstalleerd heeft.
///
/// Eén keer. Vraagt een app het vaker, dan wordt hij weggetikt zonder lezen, en daarna ook de
/// melding die er wel toe doet. "Nu niet" is hier dus definitief en geen uitstel.
///
/// Niet bij het opstarten. De vraag staat in het scherm en onderbreekt niets; iemand die net de app
/// opent om iets op te zoeken is niet bezig met ons.
/// </summary>
public static class FeedbackVraag
{
    /// <summary>Hoe lang iemand de app moet hebben voordat de vraag zin heeft.</summary>
    public static readonly TimeSpan Wachttijd = TimeSpan.FromDays(7);

    private const string SleutelEerste = "feedback-eerste-start";
    private const string SleutelKlaar = "feedback-vraag-klaar";

    /// <summary>
    /// Legt vast wanneer deze telefoon de app voor het eerst opende. Idempotent: alleen de eerste
    /// keer schrijft hij iets, anders schuift de week elke start weer op.
    /// </summary>
    public static void OnthoudEersteStart(DateTimeOffset nu)
    {
        if (!string.IsNullOrEmpty(Preferences.Default.Get(SleutelEerste, string.Empty))) return;
        Preferences.Default.Set(SleutelEerste, nu.ToString("O", CultureInfo.InvariantCulture));
    }

    /// <summary>Mag de vraag nu gesteld worden?</summary>
    public static bool MagVragen(DateTimeOffset nu)
    {
        if (Preferences.Default.Get(SleutelKlaar, false)) return false;

        var eerste = Preferences.Default.Get(SleutelEerste, string.Empty);
        if (!DateTimeOffset.TryParse(eerste, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out var start))
        {
            return false;
        }

        return nu - start >= Wachttijd;
    }

    /// <summary>
    /// Afgehandeld, hoe dan ook. Wordt aangeroepen bij "nu niet" en bij een verstuurde opmerking:
    /// in beide gevallen is de vraag gesteld en hoeft hij nooit meer.
    /// </summary>
    public static void Beantwoord() => Preferences.Default.Set(SleutelKlaar, true);
}
