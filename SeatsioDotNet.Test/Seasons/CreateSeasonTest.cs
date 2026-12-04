using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SeatsioDotNet.Charts;
using SeatsioDotNet.Events;
using Xunit;

namespace SeatsioDotNet.Test.Seasons;

public class CreateSeasonTest : SeatsioClientTest
{
    [Fact]
    public async Task ChartKeyIsMandatory()
    {
        var chartKey = CreateTestChart();

        var season = await Client.Seasons.CreateAsync(chartKey);

        Assert.NotNull(season.Key);
        Assert.NotEqual(0, season.Id);
        Assert.True(season.IsTopLevelSeason);
        Assert.Null(season.TopLevelSeasonKey);
        Assert.Empty(season.PartialSeasonKeys);
        Assert.Empty(season.Events);
        Assert.Equal(chartKey, season.ChartKey);
        Assert.Equal("INHERIT", season.TableBookingConfig.Mode);
        Assert.True(season.SupportsBestAvailable);
        Assert.Null(season.ForSaleConfig);
        CustomAssert.CloseTo(DateTimeOffset.Now, season.CreatedOn.Value);
        Assert.Null(season.UpdatedOn);
    }

    [Fact]
    public async Task KeyCanBePassedIn()
    {
        var chartKey = CreateTestChart();

        var season = await Client.Seasons.CreateAsync(chartKey, key: "aSeason");

        Assert.Equal("aSeason", season.Key);
    } 
    
    [Fact]
    public async Task NameCanBePassedIn()
    {
        var chartKey = CreateTestChart();

        var season = await Client.Seasons.CreateAsync(chartKey, name: "aSeason");

        Assert.Equal("aSeason", season.Name);
    }

    [Fact]
    public async Task NumberOfEventsCanBePassedIn()
    {
        var chartKey = CreateTestChart();

        var season = await Client.Seasons.CreateAsync(chartKey, numberOfEvents: 2);

        Assert.Equal(2, season.Events.Count);
    }

    [Fact]
    public async Task EventKeysCanBePassedIn()
    {
        var chartKey = CreateTestChart();

        var season = await Client.Seasons.CreateAsync(chartKey, eventKeys: new[] {"event1", "event2"});

        Assert.Equal(new[] {"event1", "event2"}, season.Events.Select(e => e.Key));
    }

    [Fact]
    public async Task TableBookingConfigCanBePassedIn()
    {
        var chartKey = CreateTestChart();

        var season = await Client.Seasons.CreateAsync(chartKey, tableBookingConfig: TableBookingConfig.AllBySeat());

        Assert.Equal(TableBookingConfig.AllBySeat().Mode, season.TableBookingConfig.Mode);
    }

    [Fact]
    public async Task ChannelsCanBePassedIn()
    {
        var chartKey = CreateTestChart();
        var channels = new List<Channel>
        {
            new("channelKey1", null, "channel 1", "#FFFF00", 1, new[] {"A-1", "A-2"}, new Dictionary<string, int>()),
            new("channelKey2", null, "channel 2", "#00FFFF", 2, new String[] { }, new Dictionary<string, int>())
        };

        var season = await Client.Seasons.CreateAsync(chartKey, channels: channels);

        Assert.Equal(2, season.Channels.Count);
        Assert.Equivalent(new Channel("channelKey1", season.Channels[0].Id, "channel 1", "#FFFF00", 1, new[] {"A-1", "A-2"}, new Dictionary<string, int>()), season.Channels[0]);
        Assert.Equivalent(new Channel("channelKey2", season.Channels[1].Id, "channel 2", "#00FFFF", 2, new String[] { }, new Dictionary<string, int>()), season.Channels[1]);
    }

    [Fact]
    public async Task ForSaleConfigCanBePassedIn()
    {
        var chartKey = CreateTestChart();
        var forSaleConfig = new ForSaleConfig().WithForSale(false).WithObjects(new[] {"A-1"}).WithAreaPlaces(new() {{"GA1", 5}}).WithCategories(new[] {"Cat1"});

        var season = await Client.Seasons.CreateAsync(chartKey, forSaleConfig: forSaleConfig);

        Assert.Equivalent(forSaleConfig, season.ForSaleConfig);
    }  
    
    [Fact]
    public async Task ObjectCategoriesCanBePassedIn()
    {
        var chartKey = CreateTestChart();

        var objectCategories = new Dictionary<string, object>()
        {
            {"A-1", 10L}
        };
        var season = await Client.Seasons.CreateAsync(chartKey, objectCategories: objectCategories);
        Assert.Equal(objectCategories, season.ObjectCategories);
    }

    [Fact]
    public async Task CategoriesCanBePassedIn()
    {
        var chartKey = CreateTestChart();
        var eventCategory = new Category("eventCategory", "event-level category", "#AAABBB");
        var categories = new[] {eventCategory};

        var season = await Client.Seasons.CreateAsync(chartKey, categories: categories);

        Assert.Equal(TestChartCategories.Count + categories.Length, season.Categories.Count);
        Assert.Contains(eventCategory, season.Categories);
    }
    
    [Fact]
    public async Task ForSalePropagatedCanBePassedIn()
    {
        var chartKey = CreateTestChart();

        var season = await Client.Seasons.CreateAsync(chartKey, forSalePropagated: false);

        Assert.False(season.ForSalePropagated);
    }

    [Fact]
    public async Task PriceModifiersCanBePassedIn()
    {
        var chartKey = CreateTestChart();
        var priceModifiers = new[] {new PriceModifier("gold", "Gold", "#FFD700")};
        var objectPriceModifiers = new Dictionary<string, string> {{"A-1", "gold"}};

        var season = await Client.Seasons.CreateAsync(chartKey, priceModifiers: priceModifiers, objectPriceModifiers: objectPriceModifiers);

        Assert.Equal(priceModifiers, season.PriceModifiers);
        Assert.Equal(objectPriceModifiers, season.ObjectPriceModifiers);
    }
}
