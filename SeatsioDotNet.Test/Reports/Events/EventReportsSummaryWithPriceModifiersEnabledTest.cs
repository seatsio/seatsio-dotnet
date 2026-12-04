using System.Collections.Generic;
using System.Threading.Tasks;
using SeatsioDotNet.Events;
using Xunit;
using static SeatsioDotNet.EventReports.EventObjectInfo;

namespace SeatsioDotNet.Test.Reports.Events;

public class EventReportsSummaryWithPriceModifiersEnabledTest : SeatsioClientTest
{
    public EventReportsSummaryWithPriceModifiersEnabledTest() : base(new {priceModifiersEnabled = true})
    {
    }

    [Fact]
    public async Task SummaryContainsByPriceModifier()
    {
        var evnt = await CreateEventWithPriceModifiers();

        var report = await Client.EventReports.SummaryByStatusAsync(evnt.Key);

        Assert.Equal(new() {{"gold", 2}, {NoPriceModifier, 230}}, report[Free].byPriceModifier);
    }

    [Fact]
    public async Task DeepSummaryContainsByPriceModifier()
    {
        var evnt = await CreateEventWithPriceModifiers();

        var report = await Client.EventReports.DeepSummaryByStatusAsync(evnt.Key);

        Assert.Equal(2, report[Free].byPriceModifier["gold"].Count);
        Assert.Equal(230, report[Free].byPriceModifier[NoPriceModifier].Count);
    }

    private async Task<Event> CreateEventWithPriceModifiers()
    {
        var chartKey = CreateTestChart();
        return await Client.Events.CreateAsync(chartKey, new CreateEventParams()
            .WithPriceModifiers(new[] {new PriceModifier("gold", "Gold")})
            .WithObjectPriceModifiers(new Dictionary<string, string> {{"A-1", "gold"}, {"A-2", "gold"}}));
    }
}
