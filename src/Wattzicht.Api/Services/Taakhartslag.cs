using System.Collections.Concurrent;

namespace Wattzicht.Api.Services;

/// <summary>
/// Welke achtergrondtaak draaide wanneer voor het laatst, en ging het goed.
///
/// Dit is <see cref="Hartslag"/> uitgebreid naar alle taken in plaats van alleen de uitleesronde,
/// om dezelfde reden: een proces dat omvalt meldt zichzelf niet. Een fout komt nog in het logboek
/// terecht, maar stilte niet, en stilte is precies wat je van een omgevallen achtergrondtaak te
/// zien krijgt. Bij LaadCash heeft de sync weken stilgelegen zonder dat iemand het merkte.
///
/// Bewust in het geheugen. Het gaat om de vraag "draait dit nu nog", niet om geschiedenis, en na
/// een herstart hoort de teller ook echt opnieuw te beginnen. Een taak die nog nooit heeft gepingd
/// verdwijnt daardoor niet uit het overzicht: de taken staan vast in <see cref="Achtergrondtaken"/>
/// en wie er niet bij staat, staat er als "nog niet gedraaid".
/// </summary>
public sealed class Taakhartslag(TimeProvider clock)
{
    private readonly ConcurrentDictionary<string, Taakstand> _standen = new();

    /// <summary>De taak heeft een ronde afgerond. Detail is wat hij deed, voor het overzicht.</summary>
    public void Klaar(string taak, string? detail = null) =>
        _standen[taak] = new Taakstand(taak, clock.GetUtcNow(), true, detail);

    /// <summary>De ronde is geklapt. Dit blijft staan tot er een ronde is die wel lukt.</summary>
    public void Mislukt(string taak, string fout) =>
        _standen[taak] = new Taakstand(taak, clock.GetUtcNow(), false, fout);

    public Taakstand? Stand(string taak) => _standen.TryGetValue(taak, out var s) ? s : null;
}

/// <param name="LaatsteRonde">Wanneer deze taak voor het laatst iets afrondde.</param>
/// <param name="Gelukt">False als de laatste ronde een fout gaf.</param>
public readonly record struct Taakstand(string Taak, DateTimeOffset LaatsteRonde, bool Gelukt, string? Detail);

/// <param name="MaxStilte">
/// Hoe lang deze taak mag zwijgen voordat het een storing is. Ruim boven zijn eigen interval, want
/// een ronde die net iets later valt is geen probleem; twee gemiste rondes op rij wel.
/// </param>
/// <param name="Wat">Wat de taak doet, in één zin. Staat als tooltip in de admin.</param>
public sealed record Achtergrondtaak(string Sleutel, string Label, TimeSpan MaxStilte, string Wat);

/// <summary>
/// Alles wat vanzelf hoort te draaien, op één lijst. Hier staan de taken in plaats van verspreid
/// over de workers, zodat een taak die nooit pingt alsnog in het overzicht opvalt.
///
/// De eenmalige taken staan er niet bij. Die draaien één keer na het starten en zijn daarna met
/// recht stil; een rij die altijd oranje staat leert je af om te kijken.
/// </summary>
public static class Achtergrondtaken
{
    public const string Uitleesronde = "uitleesronde";

    public static readonly Achtergrondtaak[] Alle =
    [
        new("weer", "Weersverwachting", TimeSpan.FromHours(14),
            "Haalt de verwachting op, waar de zonopbrengst en de laadmomenten op rekenen."),
        new("slimmoment", "Slimme momenten", TimeSpan.FromHours(1),
            "Bepaalt wanneer stroom goedkoop of groen is en stuurt daar een melding over."),
        new("zonmorgen", "Zon van morgen", TimeSpan.FromHours(2),
            "Zet de verwachte opbrengst van morgen klaar voor de app en de meldingen."),
        new("prestatie", "Prestatiecontrole", TimeSpan.FromHours(14),
            "Vergelijkt wat panelen opbrengen met wat ze zouden moeten opbrengen."),
        new("maandbericht", "Maandbericht", TimeSpan.FromHours(3),
            "Kijkt elk uur of het maandoverzicht verstuurd moet worden; het gaat één keer per maand uit."),
        new("laadsessie", "Laadsessies", TimeSpan.FromHours(1),
            "Maakt van losse metingen van de laadpaal hele laadbeurten."),
        new("slimladen", "Slim laden", TimeSpan.FromMinutes(30),
            "Laat laadpalen wachten op zon of goedkope stroom, bij wie dat heeft aangezet."),
        new("abonnement", "Abonnementen", TimeSpan.FromHours(48),
            "Houdt bij welke woningen betaald zijn en wie er boven de gratis grens zit."),
        new("laadcash-promo", "LaadCash-tip", TimeSpan.FromHours(3),
            "Wijst bewoners met een laadpaal op de vergoeding via LaadCash."),
        new("opruimen", "Opruimen", TimeSpan.FromHours(48),
            "Gooit oude metingen weg en verwijdert accounts die hun e-mailadres nooit bevestigden."),
        new("enphase-geschiedenis", "Enphase-geschiedenis", TimeSpan.FromHours(1),
            "Haalt oudere dagen op bij Enphase, zodat de grafiek terugloopt tot de installatie."),
        new("laadcash-laaddata", "Laaddata naar LaadCash", TimeSpan.FromHours(1),
            "Geeft geladen kilowatturen door aan LaadCash voor de ERE-registratie."),
    ];
}
