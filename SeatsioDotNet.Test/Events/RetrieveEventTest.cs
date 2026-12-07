using System.Collections.Generic;
using System;
using System.Threading.Tasks;
using SeatsioDotNet.Events;
using Xunit;

namespace SeatsioDotNet.Test.Events;

public class RetrieveEventTest : SeatsioClientTest
{
    [Fact]
    public async Task Test()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);

        var retrievedEvent = await Client.Events.RetrieveAsync(evnt.Key);

        Assert.NotNull(retrievedEvent.Key);
        Assert.NotEqual(0, retrievedEvent.Id);
        Assert.False(retrievedEvent.IsEventInSeason);
        Assert.Equal(chartKey, retrievedEvent.ChartKey);
        Assert.Equal("INHERIT", evnt.TableBookingConfig.Mode);
        Assert.True(retrievedEvent.SupportsBestAvailable);
        Assert.Null(retrievedEvent.ForSaleConfig);
        CustomAssert.CloseTo(DateTimeOffset.Now, retrievedEvent.CreatedOn.Value);
        Assert.Null(retrievedEvent.UpdatedOn);
        Assert.Equal(TestChartCategories, retrievedEvent.Categories);
        Assert.Null(retrievedEvent.PartialSeasonKeysForEvent);
    }

    [Fact]
    public async Task RetrieveSeason()
    {
        var chartKey = CreateTestChart();

        var season = await Client.Seasons.CreateAsync(chartKey);
        var partialSeason1 = await Client.Seasons.CreatePartialSeasonAsync(season.Key);
        var partialSeason2 = await Client.Seasons.CreatePartialSeasonAsync(season.Key);

        var retrievedSeason = await Client.Events.RetrieveAsync(season.Key);

        Assert.NotNull(retrievedSeason.Key);
        Assert.NotEqual(0, retrievedSeason.Id);
        Assert.True(retrievedSeason.IsTopLevelSeason);
        Assert.Null(retrievedSeason.TopLevelSeasonKey);
        Assert.Equal(new[] {partialSeason1.Key, partialSeason2.Key}, retrievedSeason.PartialSeasonKeys);
        Assert.Empty(retrievedSeason.Events);
        Assert.Equal(chartKey, season.ChartKey);
        Assert.Equal("INHERIT", season.TableBookingConfig.Mode);
        Assert.True(season.SupportsBestAvailable);
        Assert.Null(season.ForSaleConfig);
        CustomAssert.CloseTo(DateTimeOffset.Now, season.CreatedOn.Value);
        Assert.Null(season.UpdatedOn);
        Assert.Equal(TestChartCategories, season.Categories);
        Assert.Null(season.PartialSeasonKeysForEvent);
    }

    [Fact]
    public async Task SeasonDataOfEventInSeason()
    {
        var chartKey = CreateTestChart();
        var season = await Client.Seasons.CreateAsync(chartKey,
            priceModifiers: new[] {new PriceModifier("aisle", "Aisle", "#00AAFF")},
            objectPriceModifiers: new Dictionary<string, string> {{"A-1", "aisle"}});
        var events = await Client.Seasons.CreateEventsAsync(season.Key, numberOfEvents: 1);
        await Client.Events.UpdateAsync(events[0].Key, new UpdateEventParams()
            .WithObjectPriceModifiers(new Dictionary<string, string> {{"A-2", "aisle"}}));

        var retrievedEvent = await Client.Events.RetrieveAsync(events[0].Key);

        Assert.Equal(new Dictionary<string, string> {{"A-1", "aisle"}}, retrievedEvent.Season.ObjectPriceModifiers);
        Assert.Equal(new Dictionary<string, string> {{"A-2", "aisle"}}, retrievedEvent.OwnObjectPriceModifiers);
    }

    [Fact]
    public async Task NoSeasonDataForEventOutsideSeason()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);

        var retrievedEvent = await Client.Events.RetrieveAsync(evnt.Key);

        Assert.Null(retrievedEvent.Season);
    }
}
