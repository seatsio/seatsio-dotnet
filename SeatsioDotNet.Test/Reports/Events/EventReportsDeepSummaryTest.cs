using System.Collections.Generic;
using System.Threading.Tasks;
using SeatsioDotNet.Events;
using Xunit;
using static SeatsioDotNet.EventReports.EventObjectInfo;

namespace SeatsioDotNet.Test.Reports.Events;

public class EventReportsDeepSummaryTest : SeatsioClientTest
{
    [Fact]
    public async Task WithSeasonBookingsNotPropagatedCanBeUsedToFetchAReportForAnEventInASeason()
    {
        var chartKey = CreateTestChart();
        var season = await Client.Seasons.CreateAsync(chartKey, numberOfEvents: 1);
        var evnt = season.Events[0];
        await Client.Events.BookAsync(season.Key, new[] {"A-1", "A-2"});

        var report = await Client.EventReports.WithSeasonBookingsNotPropagated().DeepSummaryByStatusAsync(evnt.Key);

        Assert.Equal(232, report[Free].Count);
    }

    [Fact]
    public async Task DeepSummaryByStatus()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);
        await Client.Events.BookAsync(evnt.Key, new[] {new ObjectProperties("A-1")});

        var report = await Client.EventReports.DeepSummaryByStatusAsync(evnt.Key);

        Assert.Equal(1, report[Booked].Count);
        Assert.Equal(1, report[Booked].bySection[NoSection].Count);
        Assert.Equal(1, report[Booked].bySection[NoSection].byAvailability[NotAvailable]);
    }

    [Fact]
    public async Task DeepSummaryByObjectType()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);

        var report = await Client.EventReports.DeepSummaryByObjectTypeAsync(evnt.Key);

        Assert.Equal(32, report["seat"].Count);
        Assert.Equal(32, report["seat"].bySection[NoSection].Count);
        Assert.Equal(32, report["seat"].bySection[NoSection].byAvailability[Available]);
    }

    [Fact]
    public async Task DeepSummaryByCategoryKey()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);
        await Client.Events.BookAsync(evnt.Key, new[] {new ObjectProperties("A-1")});

        var report = await Client.EventReports.DeepSummaryByCategoryKeyAsync(evnt.Key);

        Assert.Equal(116, report["9"].Count);
        Assert.Equal(116, report["9"].bySection[NoSection].Count);
        Assert.Equal(1, report["9"].bySection[NoSection].byAvailability[NotAvailable]);
    }

    [Fact]
    public async Task DeepSummaryByCategoryLabel()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);
        await Client.Events.BookAsync(evnt.Key, new[] {new ObjectProperties("A-1")});

        var report = await Client.EventReports.DeepSummaryByCategoryLabelAsync(evnt.Key);

        Assert.Equal(116, report["Cat1"].Count);
        Assert.Equal(116, report["Cat1"].bySection[NoSection].Count);
        Assert.Equal(1, report["Cat1"].bySection[NoSection].byAvailability[NotAvailable]);
    }

    [Fact]
    public async Task DeepSummaryBySection()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);
        await Client.Events.BookAsync(evnt.Key, new[] {new ObjectProperties("A-1")});

        var report = await Client.EventReports.DeepSummaryBySectionAsync(evnt.Key);

        Assert.Equal(232, report[NoSection].Count);
        Assert.Equal(116, report[NoSection].byCategoryLabel["Cat1"].Count);
        Assert.Equal(1, report[NoSection].byCategoryLabel["Cat1"].byAvailability[NotAvailable]);
    }

    [Fact]
    public async Task DeepSummaryByZone()
    {
        var chartKey = CreateTestChartWithZones();
        var evnt = await Client.Events.CreateAsync(chartKey);

        var report = await Client.EventReports.DeepSummaryByZoneAsync(evnt.Key);

        Assert.Equal(6032, report["midtrack"].Count);
        Assert.Equal(6032, report["midtrack"].byCategoryLabel["Mid Track Stand"].Count);
    }

    [Fact]
    public async Task DeepSummaryByAvailability()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);
        await Client.Events.BookAsync(evnt.Key, new[] {new ObjectProperties("A-1")});

        var report = await Client.EventReports.DeepSummaryByAvailabilityAsync(evnt.Key);

        Assert.Equal(1, report[NotAvailable].Count);
        Assert.Equal(1, report[NotAvailable].byCategoryLabel["Cat1"].Count);
        Assert.Equal(1, report[NotAvailable].byCategoryLabel["Cat1"].bySection[NoSection]);
    }

    [Fact]
    public async Task DeepSummaryByAvailabilityReason()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);
        await Client.Events.BookAsync(evnt.Key, new[] {new ObjectProperties("A-1")});

        var report = await Client.EventReports.DeepSummaryByAvailabilityReasonAsync(evnt.Key);

        Assert.Equal(1, report[Booked].Count);
        Assert.Equal(1, report[Booked].byCategoryLabel["Cat1"].Count);
        Assert.Equal(1, report[Booked].byCategoryLabel["Cat1"].bySection[NoSection]);
    }

    [Fact]
    public async Task DeepSummaryByChannel()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);
        await Client.Events.BookAsync(evnt.Key, new[] {new ObjectProperties("A-1")});

        var report = await Client.EventReports.DeepSummaryByChannelAsync(evnt.Key);

        Assert.Equal(232, report[NoChannel].Count);
        Assert.Equal(116, report[NoChannel].byCategoryLabel["Cat1"].Count);
        Assert.Equal(116, report[NoChannel].byCategoryLabel["Cat1"].bySection[NoSection]);
    }

    [Fact]
    public async Task DeepSummaryByPriceModifier()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey, new CreateEventParams()
            .WithPriceModifiers(new[] {new PriceModifier("gold", "Gold")})
            .WithObjectPriceModifiers(new Dictionary<string, string> {{"A-1", "gold"}, {"A-2", "gold"}}));
        await Client.Events.BookAsync(evnt.Key, new[] {new ObjectProperties("A-1")});

        var report = await Client.EventReports.DeepSummaryByPriceModifierAsync(evnt.Key);

        Assert.Equal(2, report["gold"].Count);
        Assert.Equal(2, report["gold"].byCategoryKey["9"].Count);
        Assert.Equal(1, report["gold"].byCategoryKey["9"].byStatus[Booked]);
        Assert.Equal(230, report[NoPriceModifier].Count);
    }
}
