namespace Wattzicht.Api.Services;

/// <summary>
/// Hoeveel mails mag één e-mailadres per uur krijgen van onze aanmeld- en herstelformulieren?
///
/// De limiet per IP-adres beschermt ons tegen een bot, maar niet het adres van een ander tegen een
/// mailbom: wie een adres kent kan met een formulier of drie en een paar proxy's de mailbox van een
/// onbekende vollopen laten lopen, in onze naam. Een telling per ontvanger, over alle soorten mail
/// samen, houdt dat bij drie per uur.
///
/// Wie het adres van een ander gebruikt merkt hier niets van: de aanvraag ziet er voor hem uit als een
/// gelukte aanvraag. Anders verklapt de limiet dat het adres bij ons bekend is.
///
/// In het geheugen van dit proces; na een herstart begint de telling opnieuw. Dat is hier genoeg.
/// </summary>
public sealed class OntvangerLimiet(TimeProvider clock)
{
    public const int MaximumPerUur = 3;
    public static readonly TimeSpan Venster = TimeSpan.FromHours(1);

    private readonly object _slot = new();
    private readonly Dictionary<string, Queue<DateTimeOffset>> _verstuurd = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Mag er nu een mail naar dit adres? Zo ja, dan telt deze aanvraag meteen mee.</summary>
    public bool Mag(string? adres)
    {
        if (string.IsNullOrWhiteSpace(adres)) return false;
        var sleutel = adres.Trim();
        var nu = clock.GetUtcNow();

        lock (_slot)
        {
            Opruimen(nu);

            if (!_verstuurd.TryGetValue(sleutel, out var rij))
            {
                _verstuurd[sleutel] = rij = new Queue<DateTimeOffset>();
            }

            while (rij.Count > 0 && nu - rij.Peek() >= Venster) rij.Dequeue();
            if (rij.Count >= MaximumPerUur) return false;

            rij.Enqueue(nu);
            return true;
        }
    }

    // Anders groeit de lijst met elk adres dat ooit een formulier invulde.
    private void Opruimen(DateTimeOffset nu)
    {
        if (_verstuurd.Count < 5_000) return;
        foreach (var sleutel in _verstuurd.Where(p => p.Value.Count == 0 || nu - p.Value.Peek() >= Venster)
                     .Select(p => p.Key).ToList())
        {
            _verstuurd.Remove(sleutel);
        }
    }
}
