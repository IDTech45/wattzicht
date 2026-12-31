using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Wattzicht.Api.Connectors;
using Wattzicht.Api.Data;
using Wattzicht.Api.Services;
using Wattzicht.Shared;

namespace Wattzicht.Api.Tests;

/// <summary>De ronde van slim laden van database tot opdracht, met een paal die onthoudt wat hij te horen kreeg.</summary>
public sealed class SlimLadenRondeTests
{
    private static readonly DateOnly Dag = new(2027, 3, 10);
    private readonly string _naam = Guid.NewGuid().ToString();
    private readonly FakeTimeProvider _klok = new(DutchTime.StartOfLocalDayUtc(Dag).AddHours(19));
    private readonly NepPaal _paal = new();
    private readonly CredentialProtector _protector = new(DataProtectionProvider.Create("wattzicht-tests"));

    private AppDbContext Db() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_naam).Options, TenantContext.System);

    private SlimLadenWorker Worker()
    {
        var config = new ConfigurationBuilder().Build();
        var diensten = new ServiceCollection()
            .AddSingleton<TimeProvider>(_klok)
            .AddSingleton<IConfiguration>(config)
            .AddScoped(_ => Db())
            .AddScoped<EntitlementService>()
            .BuildServiceProvider();
        return new SlimLadenWorker(
            diensten.GetRequiredService<IServiceScopeFactory>(), new ConnectorRegistry([_paal]), _protector,
            new Nachtprijzen(), new GeenWeer(), _klok, config, new Taakhartslag(_klok), NullLogger<SlimLadenWorker>.Instance);
    }

    private async Task<Guid> ZetPaalAsync(bool slim = true, bool sturen = true, DateTimeOffset? gepauzeerd = null)
    {
        await using var db = Db();
        var installateur = new Installer { Id = Guid.NewGuid(), Name = "Test", Slug = "test" };
        var woning = new Household { Id = Guid.NewGuid(), Name = "Thuis", Installer = installateur, InstallerId = installateur.Id };
        var paal = new Device
        {
            Id = Guid.NewGuid(), Household = woning, HouseholdId = woning.Id, Type = DeviceType.Charger, Brand = DeviceBrand.Easee,
            Name = "Oprit", ExternalId = "EH1", EncryptedCredentials = _protector.Protect(new Dictionary<string, string>()),
            SturenToegestaan = sturen, SlimLaden = slim, SlimLadenKwh = 20, SlimLadenGepauzeerdAt = gepauzeerd,
        };
        db.AddRange(installateur, woning, paal);
        db.Tariffs.Add(new Tariff
        {
            Id = Guid.NewGuid(), HouseholdId = woning.Id, ValidFrom = Dag.AddDays(-10),
            ImportPricePerKwh = 0.30m, ExportPricePerKwh = 0.05m, IsDynamic = true,
        });
        // De auto hangt er net aan en trekt elf kilowatt.
        for (var i = 2; i >= 0; i--)
        {
            db.Readings.Add(new Reading { DeviceId = paal.Id, Timestamp = _klok.GetUtcNow().AddMinutes(-5 * i), ChargerPowerW = 11000 });
        }

        await db.SaveChangesAsync();
        return paal.Id;
    }

    private async Task<Device> PaalAsync(Guid id)
    {
        await using var db = Db();
        return await db.Devices.IgnoreQueryFilters().SingleAsync(d => d.Id == id);
    }

    [Fact]
    public async Task S_avonds_pauze_en_in_het_goedkope_uur_weer_aan()
    {
        var id = await ZetPaalAsync();
        await Worker().RunAsync(default);
        Assert.Equal([Laadopdracht.Pauze], _paal.Opdrachten);
        Assert.NotNull((await PaalAsync(id)).SlimLadenGepauzeerdAt);

        // Een ronde later gebeurt er niets nieuws.
        _klok.Advance(TimeSpan.FromMinutes(5));
        await Worker().RunAsync(default);
        Assert.Single(_paal.Opdrachten);

        _klok.SetUtcNow(DutchTime.StartOfLocalDayUtc(Dag.AddDays(1)).AddHours(2).AddMinutes(1));
        await Worker().RunAsync(default);
        Assert.Equal([Laadopdracht.Pauze, Laadopdracht.Start], _paal.Opdrachten);
        Assert.Null((await PaalAsync(id)).SlimLadenGepauzeerdAt);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Zonder_beide_toestemmingen_gebeurt_er_niets(bool slim, bool sturen)
    {
        await ZetPaalAsync(slim, sturen);
        await Worker().RunAsync(default);
        Assert.Empty(_paal.Opdrachten);
    }

    [Fact]
    public async Task Uitgezet_terwijl_hij_op_pauze_stond_wordt_losgelaten()
    {
        var id = await ZetPaalAsync(slim: false, sturen: false, gepauzeerd: _klok.GetUtcNow().AddHours(-1));
        await Worker().RunAsync(default);
        Assert.Equal([Laadopdracht.Start], _paal.Opdrachten);
        Assert.Null((await PaalAsync(id)).SlimLadenGepauzeerdAt);
    }

    [Fact]
    public async Task Weigert_de_paal_dan_zeggen_we_waarom_en_laadt_hij_door()
    {
        var id = await ZetPaalAsync();
        _paal.Fout = "Easee nam de opdracht niet aan (400).";
        await Worker().RunAsync(default);
        var paal = await PaalAsync(id);
        Assert.Null(paal.SlimLadenGepauzeerdAt);
        Assert.Equal(_paal.Fout, paal.SlimLadenMelding);
    }

    [Fact]
    public async Task Mislukt_het_hervatten_dan_proberen_we_het_de_volgende_ronde_weer()
    {
        var id = await ZetPaalAsync(slim: false, gepauzeerd: _klok.GetUtcNow().AddHours(-1));
        _paal.Fout = "even niet";
        await Worker().RunAsync(default);
        Assert.NotNull((await PaalAsync(id)).SlimLadenGepauzeerdAt);

        _paal.Fout = null;
        _klok.Advance(TimeSpan.FromMinutes(5));
        await Worker().RunAsync(default);
        Assert.Null((await PaalAsync(id)).SlimLadenGepauzeerdAt);
    }

    private sealed class NepPaal : IDeviceConnector
    {
        public List<Laadopdracht> Opdrachten { get; } = [];
        public string? Fout { get; set; }
        public DeviceBrand Brand => DeviceBrand.Easee;
        public bool KanSturen => true;

        public Task StuurAsync(Device device, DeviceCredentials credentials, Laadopdracht opdracht, CancellationToken ct)
        {
            if (Fout is { } f) throw new ConnectorException(f);
            Opdrachten.Add(opdracht);
            return Task.CompletedTask;
        }

        public Task<ConnectResult> ConnectAsync(ConnectRequest request, CancellationToken ct) => throw new NotSupportedException();
        public Task<DeviceReading> ReadAsync(Device device, DeviceCredentials credentials, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Nachtprijzen : IPriceProvider
    {
        public string Source => "test";
        public Task<IReadOnlyList<HourPrice>> GetPricesAsync(DateOnly today, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<HourPrice>>(Enumerable.Range(0, 48)
                .Select(i => DutchTime.StartOfLocalDayUtc(today).AddHours(i))
                .Select(t => new HourPrice(t, DutchTime.LocalHour(t) is >= 2 and < 5 ? 0.02m : 0.20m)).ToList());
    }

    private sealed class GeenWeer : IWeatherProvider
    {
        public Task<(double Lat, double Lon)?> GeocodeAsync(string place, CancellationToken ct) => Task.FromResult<(double, double)?>(null);
        public Task<IReadOnlyDictionary<DateOnly, double>> DailyIrradianceAsync(double lat, double lon, CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<DateOnly, double>>(new Dictionary<DateOnly, double>());
        public Task<IReadOnlyList<HourlyIrradiance>> HourlyForecastAsync(double lat, double lon, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<HourlyIrradiance>>([]);
        public Task<IReadOnlyList<DagWeer>> DailyForecastAsync(double lat, double lon, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DagWeer>>([]);
    }
}
