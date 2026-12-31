using Microsoft.EntityFrameworkCore;
using Wattzicht.Api.Data;
using Wattzicht.Api.Services;
using Wattzicht.Shared;

namespace Wattzicht.Api.Endpoints;

/// <summary>
/// De energieadviseur: de coach, het maandrapport, de batterijsimulator en de twee vergelijkingen.
///
/// Wat al gratis was blijft gratis (de coach is de dagtip in het groot, de batterij stond er al). Het
/// maandrapport en de vergelijkingen horen bij Plus, volgens de regel uit docs/VERDIENMODEL.md: zien is
/// gratis, begrijpen en besparen is Plus.
/// </summary>
public static class InzichtEndpoints
{
    public static IEndpointRouteBuilder MapInzichtEndpoints(this IEndpointRouteBuilder app)
    {
        var groep = app.MapGroup("/insights")
            .RequireAuthorization(AuthPolicies.Resident)
            .WithTags("Energieadviseur");

        groep.MapGet("/coach", CoachAsync)
            .WithSummary("Het voorstel voor vandaag of morgen, met de zonverwachting van de komende dagen.")
            .Produces<CoachDto>();

        groep.MapGet("/total", TotaalAsync)
            .WithSummary("Besparing en laadvergoeding bij elkaar, over de laatste twaalf maanden.")
            .Produces<TotaalDto>();

        groep.MapGet("/battery", BatterijAsync)
            .WithSummary("Wat een batterij van deze maat en prijs bij deze woning zou doen.")
            .Produces<BatterijSimulatieDto>()
            .ProducesValidationProblem();

        groep.MapGet("/contract", ContractAsync)
            .WithSummary("Vast tegenover dynamisch, nagerekend op de eigen uren.")
            .Produces<ContractVergelijkingDto>()
            .Produces(StatusCodes.Status402PaymentRequired);

        groep.MapGet("/month", MaandAsync)
            .WithSummary("Het rapport van één maand; zonder parameters de vorige maand.")
            .Produces<MaandrapportDto>()
            .Produces(StatusCodes.Status402PaymentRequired);

        groep.MapGet("/compare", VergelijkAsync)
            .WithSummary("Het eigen verbruik naast dat van een huishouden met evenveel mensen.")
            .Produces<WoningVergelijkingDto>()
            .Produces(StatusCodes.Status402PaymentRequired);

        return app;
    }

    private static async Task<IResult> CoachAsync(
        HttpContext http, AppDbContext db, SummaryService summaries, IPriceProvider prices, IWeatherProvider weather,
        IConfiguration configuration, InsightsService insights, TimeProvider clock, CancellationToken ct)
    {
        var woningId = http.User.GetHouseholdId()!.Value;
        var (invoer, vandaag, _) = await AdviceEndpoints.BouwInvoerAsync(
            woningId, http.Request.Taal(), db, summaries, prices, weather, configuration, insights, clock, ct);

        return Results.Ok(Energiecoach.Bouw(await BouwCoachInvoerAsync(woningId, invoer, vandaag, db, weather, ct)));
    }

    /// <summary>Wat de coach nog nodig heeft bovenop de invoer van het gewone advies.</summary>
    internal static async Task<CoachInvoer> BouwCoachInvoerAsync(
        Guid woningId, AdviceInput invoer, DateOnly vandaag, AppDbContext db, IWeatherProvider weather, CancellationToken ct)
    {
        var plaats = await db.Households
            .Where(h => h.Id == woningId)
            .Select(h => new { h.Latitude, h.Longitude })
            .FirstOrDefaultAsync(ct);

        IReadOnlyList<DagWeer> weer = [];
        if (plaats is { Latitude: { } lat, Longitude: { } lon })
        {
            weer = await weather.DailyForecastAsync(lat, lon, ct);
            // Het gewone advies kijkt met opzet niet verder dan morgen; de coach laat ook de dagen erna zien.
            invoer = invoer with { Forecast = await weather.HourlyForecastAsync(lat, lon, Energiecoach.DagenVooruit, ct) };
        }

        var vanaf = vandaag.AddDays(-30);
        var dagen = await db.DailySummaries
            .Where(s => s.HouseholdId == woningId && s.Date >= vanaf && s.Date < vandaag)
            .Select(s => new { s.PvKwh, s.ExportKwh, s.ImportKwh })
            .ToListAsync(ct);
        var opwek = dagen.Sum(d => d.PvKwh);
        double? zelf = opwek > 1 && dagen.Any(d => d.ExportKwh > 0 || d.ImportKwh > 0)
            ? Math.Clamp((opwek - dagen.Sum(d => d.ExportKwh)) / opwek, 0, 1)
            : null;

        var eersteVanMaand = new DateOnly(vandaag.Year, vandaag.Month, 1);
        var maand = await db.DailySummaries
            .Where(s => s.HouseholdId == woningId && s.Date >= eersteVanMaand && s.Date <= vandaag)
            .Select(s => new { s.Date, s.SavedEur })
            .ToListAsync(ct);

        var laadpaal = await db.Devices
            .Where(d => d.HouseholdId == woningId && d.Type == DeviceType.Charger)
            .Select(d => d.Name)
            .FirstOrDefaultAsync(ct);

        // Vandaag loopt nog, dus telt hij niet mee in het gemiddelde waarop de maandverwachting rust.
        return new CoachInvoer(
            invoer, vandaag, zelf, laadpaal,
            maand.Sum(m => m.SavedEur),
            maand.Count(m => m.Date < vandaag),
            weer);
    }

    private static async Task<IResult> TotaalAsync(
        HttpContext http, AppDbContext db, LaadcashPromotie laadcash, TimeProvider clock, CancellationToken ct)
    {
        var woningId = http.User.GetHouseholdId()!.Value;
        var vandaag = DutchTime.LocalDate(clock.GetUtcNow());
        var vanaf = vandaag.AddDays(-365);
        var bespaard = await db.DailySummaries
            .Where(s => s.HouseholdId == woningId && s.Date > vanaf && s.Date <= vandaag && s.SavedEur > 0)
            .Select(s => s.SavedEur)
            .ToListAsync(ct);
        var promo = await laadcash.VoorWoningAsync(woningId, ct);

        return Results.Ok(new TotaalDto(
            Math.Round(bespaard.Sum(), 2), bespaard.Count,
            promo.Linked, promo.Linked ? promo.EarnedThisYearEur : null, promo.Linked ? promo.PaidEur : null,
            promo is { Linked: false, EstimatedYearlyEur: > 0 } ? promo.EstimatedYearlyEur : null));
    }

    private static async Task<IResult> BatterijAsync(
        HttpContext http, AppDbContext db, SummaryService summaries, TimeProvider clock, CancellationToken ct,
        double kwh = 10, decimal? price = null)
    {
        if (kwh is < 1 or > 60)
        {
            return Fout("kwh", "Kies een batterij tussen 1 en 60 kWh.");
        }

        if (price is < 0 or > 100_000)
        {
            return Fout("price", "Vul een prijs in tussen 0 en 100.000 euro.");
        }

        var woningId = http.User.GetHouseholdId()!.Value;
        var vandaag = DutchTime.LocalDate(clock.GetUtcNow());
        var dagen = await DagenAsync(db, woningId, vandaag.AddDays(-365), vandaag.AddDays(-1), ct);
        var rates = await summaries.GetRatesAsync(woningId, vandaag, ct);
        var heeftAl = await db.Devices.AnyAsync(d => d.HouseholdId == woningId && d.Type == DeviceType.Battery, ct);
        return Results.Ok(BatterijSimulator.Reken(dagen, rates, kwh, price) with { HeeftAlBatterij = heeftAl });
    }

    private static async Task<IResult> ContractAsync(
        HttpContext http, AppDbContext db, SummaryService summaries, IPriceProvider prices, UurVerbruik uurVerbruik,
        EntitlementService entitlement, IConfiguration configuration, TimeProvider clock, CancellationToken ct)
    {
        var woningId = http.User.GetHouseholdId()!.Value;
        if (!await entitlement.MagPlusFunctieAsync(woningId, ct)) return AlleenPlus("Vast en dynamisch vergelijken");

        var vandaag = DutchTime.LocalDate(clock.GetUtcNow());
        var van = DutchTime.StartOfLocalDayUtc(vandaag.AddDays(-30));
        var tot = DutchTime.StartOfLocalDayUtc(vandaag);

        var uren = await uurVerbruik.VanWoningAsync(woningId, van, tot, ct);
        var prijzen = uren.Count == 0 ? [] : await prices.GetHistoryAsync(vandaag.AddDays(-30), vandaag.AddDays(-1), ct);
        var tarief = await db.Tariffs
            .Where(t => t.HouseholdId == woningId && t.ValidFrom <= vandaag)
            .OrderByDescending(t => t.ValidFrom)
            .Select(t => (bool?)t.IsDynamic)
            .FirstOrDefaultAsync(ct);
        var rates = await summaries.GetRatesAsync(woningId, vandaag, ct);

        return Results.Ok(ContractVergelijker.Reken(
            uren, prijzen, rates, tarief ?? false,
            configuration.GetValue("Advice:SurchargePerKwh", AdviceEngine.DefaultSurchargePerKwh))
            with { EigenTarief = tarief is not null });
    }

    private static async Task<IResult> MaandAsync(
        HttpContext http, AppDbContext db, SummaryService summaries, EntitlementService entitlement,
        TimeProvider clock, CancellationToken ct, int? year = null, int? month = null)
    {
        var woningId = http.User.GetHouseholdId()!.Value;
        if (!await entitlement.MagPlusFunctieAsync(woningId, ct)) return AlleenPlus("Je maandrapport");

        var vandaag = DutchTime.LocalDate(clock.GetUtcNow());
        var standaard = new DateOnly(vandaag.Year, vandaag.Month, 1).AddMonths(-1);
        var (jaar, maandNr) = (year ?? standaard.Year, month ?? standaard.Month);
        if (jaar is < 2010 or > 2100 || maandNr is < 1 or > 12 || new DateOnly(jaar, maandNr, 1) > vandaag)
        {
            return Fout("month", "Kies een maand die al begonnen is.");
        }

        var maand = new DateOnly(jaar, maandNr, 1);
        var rijen = await RijenAsync(db, woningId, maand, maand.AddMonths(1).AddDays(-1), ct);
        var dagen = new List<RapportDag>(rijen.Count);
        foreach (var rij in rijen)
        {
            dagen.Add(new RapportDag(rij.Dag, rij.Eur, await summaries.GetRatesAsync(woningId, rij.Dag.Date, ct)));
        }

        var vorige = await RijenAsync(db, woningId, maand.AddMonths(-1), maand.AddDays(-1), ct);
        var vorigJaar = await RijenAsync(db, woningId, maand.AddYears(-1), maand.AddYears(-1).AddMonths(1).AddDays(-1), ct);
        var leverancier = await db.SupplierUsages
            .Where(x => x.HouseholdId == woningId && x.Month == maand)
            .Select(x => (double?)x.ImportKwh)
            .FirstOrDefaultAsync(ct);

        return Results.Ok(MaandrapportBouwer.Bouw(
            maand, dagen,
            vorige.Count > 0 ? vorige.Sum(r => r.Eur) : null,
            vorigJaar.Count > 0 ? vorigJaar.Sum(r => r.Dag.PvKwh) : null,
            leverancier));
    }

    private static async Task<IResult> VergelijkAsync(
        HttpContext http, AppDbContext db, EntitlementService entitlement, TimeProvider clock, CancellationToken ct)
    {
        var woningId = http.User.GetHouseholdId()!.Value;
        if (!await entitlement.MagPlusFunctieAsync(woningId, ct)) return AlleenPlus("Je verbruik vergelijken");

        var vandaag = DutchTime.LocalDate(clock.GetUtcNow());
        var bewoners = await db.Households.Where(h => h.Id == woningId).Select(h => h.Bewoners).FirstOrDefaultAsync(ct);
        var dagen = await DagenAsync(db, woningId, vandaag.AddDays(-365), vandaag.AddDays(-1), ct);
        return Results.Ok(WoningVergelijker.Reken(dagen, bewoners));
    }

    private static Task<List<InsightDay>> DagenAsync(AppDbContext db, Guid woningId, DateOnly van, DateOnly tot, CancellationToken ct) =>
        db.DailySummaries
            .Where(s => s.HouseholdId == woningId && s.Date >= van && s.Date <= tot)
            .OrderBy(s => s.Date)
            .Select(s => new InsightDay(s.Date, s.PvKwh, s.SelfUseKwh, s.ExportKwh, s.ImportKwh, s.ChargedKwh, s.BatteryDischargedKwh))
            .ToListAsync(ct);

    private static async Task<List<(InsightDay Dag, decimal Eur)>> RijenAsync(
        AppDbContext db, Guid woningId, DateOnly van, DateOnly tot, CancellationToken ct)
    {
        var rijen = await db.DailySummaries
            .Where(s => s.HouseholdId == woningId && s.Date >= van && s.Date <= tot)
            .OrderBy(s => s.Date)
            .Select(s => new
            {
                Dag = new InsightDay(s.Date, s.PvKwh, s.SelfUseKwh, s.ExportKwh, s.ImportKwh, s.ChargedKwh, s.BatteryDischargedKwh),
                s.SavedEur
            })
            .ToListAsync(ct);
        return rijen.Select(r => (r.Dag, r.SavedEur)).ToList();
    }

    private static IResult AlleenPlus(string functie) =>
        Results.Json(new { reden = PlusGrens.Reden(functie) }, statusCode: StatusCodes.Status402PaymentRequired);

    private static IResult Fout(string veld, string tekst) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [veld] = [tekst] });
}
