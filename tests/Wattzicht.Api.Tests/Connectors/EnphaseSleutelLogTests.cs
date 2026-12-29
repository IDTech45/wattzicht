using Wattzicht.Api.Connectors;
using Xunit;

namespace Wattzicht.Api.Tests.Connectors;

/// <summary>De Enphase API-sleutel stond in de API-log (28-12-2026) en ging zo ook naar Sentry.</summary>
public class EnphaseSleutelLogTests
{
    [Theory]
    [InlineData("/api/v4/systems/1/energy_lifetime?key=8cb1978e&start_date=2026-12-20", "/api/v4/systems/1/energy_lifetime?key=***&start_date=2026-12-20")]
    [InlineData("/api/v4/systems/1/summary?start_date=2026-12-20&key=abc", "/api/v4/systems/1/summary?start_date=2026-12-20&key=***")]
    [InlineData("/api/v4/systems/1/summary", "/api/v4/systems/1/summary")]
    public void De_sleutel_verdwijnt_uit_de_url(string url, string verwacht)
    {
        Assert.Equal(verwacht, EnphaseConnector.ZonderSleutel(url));
    }
}
