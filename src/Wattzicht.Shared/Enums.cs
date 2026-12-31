using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wattzicht.Shared;

/// <summary>Soort apparaat dat Wattzicht uitleest.</summary>
public enum DeviceType
{
    /// <summary>Omvormer van zonnepanelen.</summary>
    Inverter = 0,

    /// <summary>Thuisbatterij.</summary>
    Battery = 1,

    /// <summary>Laadpaal voor de elektrische auto.</summary>
    Charger = 2,

    /// <summary>Slimme-meteruitlezer (P1-poort).</summary>
    P1Meter = 3
}

/// <summary>Merk/fabrikant van het apparaat; bepaalt welke connector wordt gebruikt.</summary>
public enum DeviceBrand
{
    Growatt = 0,
    Sessy = 1,
    Deye = 2,
    Alfen = 3,
    Zaptec = 4,
    HomeWizard = 5,
    Solax = 6,
    Enphase = 7,
    Peblar = 8,
    Easee = 9,
    SolarEdge = 10,

    /// <summary>Demo-apparaat met gesimuleerde data; geen echte verbinding.</summary>
    Demo = 99
}

/// <summary>Soort storing/melding.</summary>
public enum AlertType
{
    /// <summary>Al langer dan 30 minuten geen meting ontvangen.</summary>
    NoData = 0,

    /// <summary>Geen zonopwek overdag terwijl dat wel verwacht wordt.</summary>
    ZeroProduction = 1,

    /// <summary>Apparaat meldt zichzelf offline of de verbinding mislukt.</summary>
    Offline = 2
}

/// <summary>Rol van een ingelogde gebruiker.</summary>
public enum UserRole
{
    /// <summary>Bewoner van een huishouden.</summary>
    Resident = 0,

    /// <summary>Installateur; ziet alle huishoudens van zijn eigen bedrijf.</summary>
    Installer = 1,

    /// <summary>
    /// Beheerder van Wattzicht zelf: ziet alle installateurs en al hun huishoudens, dwars door de
    /// tenantgrens heen. Bewust een eigen rol en geen installateur met extra rechten, want elke
    /// installateursvraag filtert op zijn eigen bedrijf en dat moet zo blijven.
    /// </summary>
    Admin = 2
}

/// <summary>Uitkomst van de prestatiecheck.</summary>
[JsonConverter(typeof(LowerCaseEnumConverter<PerformanceStatus>))]
public enum PerformanceStatus
{
    /// <summary>Nog te weinig dagen met data of weer.</summary>
    Unknown = 0,

    /// <summary>Levert wat het weer toelaat.</summary>
    Ok = 1,

    /// <summary>Levert structureel minder dan het weer toelaat (vuil, schaduw of defect).</summary>
    Low = 2
}

/// <summary>Soort kans voor de installateur.</summary>
[JsonConverter(typeof(LowerCaseEnumConverter<OpportunityKind>))]
public enum OpportunityKind
{
    Battery = 0,
    SmartCharging = 1,
    Inspection = 2,
    DynamicContract = 3,

    /// <summary>Er wordt thuis geladen, maar de laadvergoeding wordt niet geïnd.</summary>
    Laadcash = 4
}

/// <summary>
/// Hoe een dag eruitziet, zoals de app hem met een icoon toont.
///
/// Dit komt uit de WMO-code van Open-Meteo, die honderd waarden kent waarvan wij er zeven kunnen
/// tekenen. De omzetting staat in de weerprovider: hier staat alleen wat de app kan laten zien, want
/// een achtste soort betekent een achtste icoon en dat is werk in de app, niet op de server.
/// </summary>
public enum WeerSoort
{
    /// <summary>Onbewolkt tot vrijwel onbewolkt.</summary>
    Zonnig = 0,

    /// <summary>Half bewolkt; zon en wolken wisselen elkaar af.</summary>
    HalfBewolkt = 1,

    /// <summary>Dicht bewolkt.</summary>
    Bewolkt = 2,

    Mist = 3,
    Regen = 4,
    Sneeuw = 5,
    Onweer = 6
}

/// <summary>Soort slim-sturen-tip.</summary>
public enum AdviceTipKind
{
    /// <summary>Auto laden op een goedkoop of zonnig moment.</summary>
    Charger = 0,

    /// <summary>Thuisbatterij goedkoop laden en duur ontladen.</summary>
    Battery = 1,

    /// <summary>Wasmachine, vaatwasser of droger verschuiven.</summary>
    Appliance = 2,

    /// <summary>Teruglevering vermijden bij een negatieve prijs.</summary>
    Export = 3
}

/// <summary>
/// Status van een huishouden zoals de installateur die ziet.
/// Wordt in JSON als kleine letters geserialiseerd (<c>online</c>, <c>fault</c>, <c>nodata</c>) voor het portal.
/// </summary>
[JsonConverter(typeof(LowerCaseEnumConverter<HouseholdStatus>))]
public enum HouseholdStatus
{
    /// <summary>Alles werkt, recente data aanwezig.</summary>
    Online = 0,

    /// <summary>Er staat minstens één open melding.</summary>
    Fault = 1,

    /// <summary>Geen enkel apparaat gekoppeld of al meer dan een dag geen data.</summary>
    NoData = 2
}

/// <summary>Serialiseert een enum als tekst in kleine letters; lezen is hoofdletterongevoelig.</summary>
public sealed class LowerCaseEnumConverter<TEnum>() : JsonStringEnumConverter<TEnum>(LowerCaseNamingPolicy.Instance, allowIntegerValues: true)
    where TEnum : struct, Enum;

/// <summary>Naamgevingsbeleid: alles in kleine letters.</summary>
public sealed class LowerCaseNamingPolicy : JsonNamingPolicy
{
    public static LowerCaseNamingPolicy Instance { get; } = new();

    public override string ConvertName(string name) => name.ToLowerInvariant();
}

/// <summary>
/// De woning zonder installateur.
///
/// In de database hoort elke woning bij een installateur, ook wie zich zelf aanmeldde zonder code. Die
/// komen bij Wattzicht zelf te staan. Voor de bewoner is dat geen installateur: er hoort geen naam
/// rechtsboven in zijn app, geen offerteknop en geen aanbod van een bedrijf dat hij nooit zag.
///
/// Deze code staat hier omdat zowel de server als de app hem moet herkennen.
/// </summary>
public static class Installateurs
{
    /// <summary>Slug van de installateur die "geen installateur" betekent.</summary>
    public const string GeenSlug = "wattzicht";

    /// <summary>Of deze slug een echt installatiebedrijf is.</summary>
    public static bool IsEchteInstallateur(string? slug) =>
        !string.IsNullOrWhiteSpace(slug) && !slug.Equals(GeenSlug, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Wat voor soort opmerking het is. De afzender kiest dit zelf.</summary>
public enum FeedbackSoort
{
    /// <summary>Werkt wel, maar kan beter.</summary>
    Beter = 0,

    /// <summary>Er zit iets fout.</summary>
    Fout = 1,

    /// <summary>Zou hier ook moeten kunnen.</summary>
    Idee = 2,

    /// <summary>Dit bevalt juist goed. Telt mee: het zegt wat je niet moet weggooien.</summary>
    Goed = 3,
}

/// <summary>Hoe ver wij ermee zijn.</summary>
public enum FeedbackStatus
{
    Nieuw = 0,

    /// <summary>Gelezen en we gaan er iets mee doen.</summary>
    Opgepakt = 1,

    /// <summary>Af. Zit in een versie die uit is.</summary>
    Gedaan = 2,

    /// <summary>Bewust niet. De notitie zegt waarom.</summary>
    NietGedaan = 3,
}
