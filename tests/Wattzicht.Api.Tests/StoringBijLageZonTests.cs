using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Wattzicht.Api.Data;
using Wattzicht.Api.Services;
using Wattzicht.Shared;

namespace Wattzicht.Api.Tests;

/// <summary>Nul watt is alleen een storing als de zon hoog genoeg staat om iets op te leveren.</summary>
public sealed class StoringBijLageZonTests
{
    private static async Task<int> MeldingenAsync(string moment, double watt)
    {
        var t = DateTimeOffset.Parse(moment);
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, TenantContext.System);
        var omvormer = new Device { Id = Guid.NewGuid(), Type = DeviceType.Inverter, Name = "Dak", ExternalId = "1" };
        var dienst = new AlertService(db, new FakeTimeProvider(t), NullLogger<AlertService>.Instance);
        await dienst.CheckZeroProductionAsync(omvormer, new Reading { DeviceId = omvormer.Id, Timestamp = t, PvPowerW = watt }, default);
        return dienst.Opened.Count;
    }

    [Theory]
    [InlineData("2026-12-31T15:45:00+01:00", 0)] // de valse melding van elke middag
    [InlineData("2026-12-31T10:01:00+01:00", 0)]
    [InlineData("2026-12-31T12:30:00+01:00", 1)]
    [InlineData("2026-12-31T14:00:00+01:00", 1)]
    [InlineData("2026-06-21T15:45:00+02:00", 1)]
    [InlineData("2026-06-21T10:05:00+02:00", 1)]
    [InlineData("2026-06-21T21:00:00+02:00", 0)]
    public async Task Een_melding_hangt_af_van_de_zon(string moment, int verwacht) =>
        Assert.Equal(verwacht, await MeldingenAsync(moment, 0));

    [Fact]
    public async Task Met_opwek_is_er_nooit_een_melding() => Assert.Equal(0, await MeldingenAsync("2026-06-21T13:00:00+02:00", 5));

    [Theory]
    [InlineData("2026-12-21T12:39:00+01:00", 14.4)] // middaghoogte = 90 - 52,2 -/+ 23,4
    [InlineData("2026-06-21T13:39:00+02:00", 61.2)]
    public void De_zonshoogte_klopt_op_de_kortste_en_de_langste_dag(string moment, double graden) =>
        Assert.InRange(AlertService.Zonshoogte(DateTimeOffset.Parse(moment)), graden - 0.7, graden + 0.7);
}
