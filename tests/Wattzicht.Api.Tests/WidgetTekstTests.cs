using Wattzicht.Shared;

namespace Wattzicht.Api.Tests;

public sealed class WidgetTekstTests
{
    private static readonly DateTimeOffset Nu = new(DateTime.Today.AddHours(14), TimeZoneInfo.Local.GetUtcOffset(DateTime.Today.AddHours(14)));

    private static DashboardDto Dashboard(DateTimeOffset? gemeten, double net = 0, bool meetNet = true, double zon = 2140)
    {
        var dag = new DailySummaryDto(DateOnly.FromDateTime(Nu.Date), 6.44, 3, 1, 2, 0, 0, 0, 1.5m);
        return new DashboardDto(
            new LiveSnapshotDto(zon, 500, net, 0, null, 0, gemeten, HasGridData: meetNet), dag, dag, dag, []);
    }

    [Theory]
    [InlineData(420, true, "Nu 2,1 kW zon, 0,4 kW van het net")]
    [InlineData(-1600, true, "Nu 2,1 kW zon, 1,6 kW terug naar het net")]
    [InlineData(420, false, "Nu 2,1 kW zon")]
    [InlineData(10, true, "Nu 2,1 kW zon")]
    public void Een_verse_meting_zegt_wat_er_nu_gebeurt(double net, bool meetNet, string zin)
    {
        var w = WidgetTekst.Van(Dashboard(Nu.AddMinutes(-3), net, meetNet), "nl", Nu);
        Assert.Equal(new WidgetTekst("6,4 kWh", "€ 1,50", zin), w);
    }

    [Fact]
    public void In_het_donker_staat_er_geen_nul() =>
        Assert.Equal("Nu geen zon, 0,4 kW van het net", WidgetTekst.Van(Dashboard(Nu, 420, zon: 0), "nl", Nu).Nu);

    [Fact]
    public void Een_oudere_meting_heet_geen_nu() =>
        Assert.Equal(new WidgetTekst("6,4 kWh", "€ 1,50", "Laatste meting 11:00"),
            WidgetTekst.Van(Dashboard(Nu.AddHours(-3)), "nl", Nu));

    [Fact]
    public void Cijfers_van_gisteren_staan_niet_onder_vandaag()
    {
        var w = WidgetTekst.Van(Dashboard(Nu.AddDays(-1)), "nl", Nu);
        Assert.Equal(("–", "–"), (w.Opgewekt, w.Bespaard));
        Assert.StartsWith("Laatste meting ", w.Nu);
    }

    [Fact]
    public void Nog_nooit_gemeten_is_geen_nul() =>
        Assert.Equal("–", WidgetTekst.Van(Dashboard(null), "nl", Nu).Opgewekt);
}
