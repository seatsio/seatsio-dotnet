using System.Collections.Generic;
using System.Threading.Tasks;
using FluentAssertions;
using SeatsioDotNet.Events;
using Xunit;

namespace SeatsioDotNet.Test.Events;

public class ChangeBestAvailableObjectStatusTest : SeatsioClientTest
{
    [Fact]
    public async Task Number()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);

        var bestAvailableResult = await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(3), "foo");

        Assert.True(bestAvailableResult.NextToEachOther);
        Assert.Equal(new[] {"A-4", "A-5", "A-6"}, bestAvailableResult.Objects);
    }

    [Fact]
    public async Task ObjectDetails()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);

        var bestAvailableResult = await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(2), "foo");

        var reportItem = bestAvailableResult.ObjectDetails["A-4"];
        Assert.Equal("A-4", reportItem.Label);
        reportItem.Labels.Should().BeEquivalentTo(new Labels("4", "seat", "A", "row"));
        reportItem.IDs.Should().BeEquivalentTo(new IDs("4", "A", null));
        Assert.Equal("foo", reportItem.Status);
        Assert.Equal("Cat1", reportItem.CategoryLabel);
        Assert.Equal("9", reportItem.CategoryKey);
        Assert.Equal("seat", reportItem.ObjectType);
        Assert.Null(reportItem.TicketType);
        Assert.Null(reportItem.OrderId);
        Assert.True(reportItem.ForSale);
        Assert.Null(reportItem.Section);
        Assert.Null(reportItem.Entrance);
        Assert.Null(reportItem.NumBooked);
        Assert.Null(reportItem.Capacity);
        Assert.Equal("A-3", reportItem.LeftNeighbour);
        Assert.Equal("A-5", reportItem.RightNeighbour);
    }

    [Fact]
    public async Task Categories()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);

        var bestAvailableResult = await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(3, new[] {"cat2"}), "foo");

        Assert.True(bestAvailableResult.NextToEachOther);
        Assert.Equal(new[] {"C-4", "C-5", "C-6"}, bestAvailableResult.Objects);
    }

    [Fact]
    public async Task Zone()
    {
        var chartKey = CreateTestChartWithZones();
        var evnt = await Client.Events.CreateAsync(chartKey);

        var bestAvailableResultMidtrack = await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(1, zone: "midtrack"), "foo");
        Assert.Equal(new[] {"MT3-A-139"}, bestAvailableResultMidtrack.Objects);

        var bestAvailableResultFinishline = await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(1, zone: "finishline"), "foo");
        Assert.Equal(new[] {"Goal Stand 4-A-1"}, bestAvailableResultFinishline.Objects);
    }   
    
    [Fact]
    public async Task Sections()
    {
        var chartKey = CreateTestChartWithSections();
        var evnt = await Client.Events.CreateAsync(chartKey);

        var bestAvailableResultSectionA = await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(1, sections: new [] {"Section A"}), "foo");
        Assert.Equal(new[] {"Section A-A-1"}, bestAvailableResultSectionA.Objects);

        var bestAvailableResultSectionB = await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(1, sections: new [] {"Section B"}), "foo");
        Assert.Equal(new[] {"Section B-A-1"}, bestAvailableResultSectionB.Objects);
    }

    [Fact]
    public async Task ExtraData()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);
        var extraData = new[]
        {
            new Dictionary<string, object> {{"foo", "bar"}},
            new Dictionary<string, object> {{"foo", "baz"}}
        };

        var bestAvailableResult = await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(2, extraData: extraData), "foo");

        Assert.Equal(new[] {"A-4", "A-5"}, bestAvailableResult.Objects);
        Assert.Equal(new Dictionary<string, object> {{"foo", "bar"}}, (await Client.Events.RetrieveObjectInfoAsync(evnt.Key, "A-4")).ExtraData);
        Assert.Equal(new Dictionary<string, object> {{"foo", "baz"}}, (await Client.Events.RetrieveObjectInfoAsync(evnt.Key, "A-5")).ExtraData);
    }

    [Fact]
    public async Task DoNotTryToPreventOrphanSeats()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);
        await Client.Events.BookAsync(evnt.Key, new[] {"A-4", "A-5"});

        var bestAvailableResult = await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(2, tryToPreventOrphanSeats: false), "foo");

        Assert.Equal(new[] {"A-2", "A-3"}, bestAvailableResult.Objects);
    }

    [Fact]
    public async Task TicketTypes()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);
        var extraData = new[]
        {
            new Dictionary<string, object> {{"foo", "bar"}},
            new Dictionary<string, object> {{"foo", "baz"}}
        };

        var bestAvailableResult = await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(2, ticketTypes: new[] {"adult", "child"}), "foo");

        Assert.Equal(new[] {"A-4", "A-5"}, bestAvailableResult.Objects);
        Assert.Equal("adult", (await Client.Events.RetrieveObjectInfoAsync(evnt.Key, "A-4")).TicketType);
        Assert.Equal("child", (await Client.Events.RetrieveObjectInfoAsync(evnt.Key, "A-5")).TicketType);
    }

    [Fact]
    public async Task KeepExtraDataTrue()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);
        var extraData = new Dictionary<string, object> {{"foo1", "bar1"}};
        await Client.Events.UpdateExtraDataAsync(evnt.Key, "A-5", extraData);

        await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(1), "someStatus", null, null, true);

        Assert.Equal(extraData, (await Client.Events.RetrieveObjectInfoAsync(evnt.Key, "A-5")).ExtraData);
    }

    [Fact]
    public async Task KeepExtraDataFalse()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);
        var extraData = new Dictionary<string, object> {{"foo1", "bar1"}};
        await Client.Events.UpdateExtraDataAsync(evnt.Key, "A-5", extraData);

        await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(1), "someStatus", null, null, false);

        Assert.Null((await Client.Events.RetrieveObjectInfoAsync(evnt.Key, "A-5")).ExtraData);
    }

    [Fact]
    public async Task NoKeepExtraData()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);
        var extraData = new Dictionary<string, object> {{"foo1", "bar1"}};
        await Client.Events.UpdateExtraDataAsync(evnt.Key, "A-5", extraData);

        await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(1), "someStatus");

        Assert.Null((await Client.Events.RetrieveObjectInfoAsync(evnt.Key, "A-5")).ExtraData);
    }

    [Fact]
    public async Task ChannelKeys()
    {
        var chartKey = CreateTestChart();
        var channels = new List<Channel>
        {
            new("channelKey1", null, "channel 1", "#FFFF00", 1, new[] {"A-6"}, new Dictionary<string, int>())
        };
        var evnt = await Client.Events.CreateAsync(chartKey, new CreateEventParams().WithChannels(channels));

        var bestAvailableResult = await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(1), "someStatus", channelKeys: new[] {"channelKey1"});

        Assert.Equal(new[] {"A-6"}, bestAvailableResult.Objects);
    }

    [Fact]
    public async Task IgnoreChannels()
    {
        var chartKey = CreateTestChart();
        var channels = new List<Channel>
        {
            new("channelKey1", null, "channel 1", "#FFFF00", 1, new[] {"A-5"}, new Dictionary<string, int>())
        };
        var evnt = await Client.Events.CreateAsync(chartKey, new CreateEventParams().WithChannels(channels));

        var bestAvailableResult = await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(1), "someStatus", ignoreChannels: true);

        Assert.Equal(new[] {"A-5"}, bestAvailableResult.Objects);
    }

    [Fact]
    public async Task AccessibleSeats()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);

        var bestAvailableResult = await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(3, accessibleSeats: 1), "foo");

        Assert.True(bestAvailableResult.NextToEachOther);
        Assert.Equal(new[] {"A-6", "A-7", "A-8"}, bestAvailableResult.Objects);
    }

    [Fact]
    public async Task NotFoundThrowsBestAvailableObjectsNotFoundException()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);

        var exception = await Assert.ThrowsAsync<BestAvailableObjectsNotFoundException>(async () =>
        {
            await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(3000), "foo");
        });

        Assert.IsType<BestAvailableObjectsNotFoundException>(exception);
        Assert.Equal("Best available objects not found.", exception.Message);
    }

    [Fact]
    public async Task NormalSeatsioExceptionIfEventNotFound()
    {
        var chartKey = CreateTestChart();
        await Client.Events.CreateAsync(chartKey);

        var exception = await Assert.ThrowsAsync<SeatsioException>(async () =>
        {
            await Client.Events.ChangeObjectStatusAsync("unknownEvent", new BestAvailable(3), "foo");
        });

        Assert.IsNotType<BestAvailableObjectsNotFoundException>(exception);
    }

    [Fact]
    public async Task PriceModifiers()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey, new CreateEventParams()
            .WithPriceModifiers(new[] {new PriceModifier("gold", "Gold")})
            .WithObjectPriceModifiers(new Dictionary<string, string> {{"C-1", "gold"}, {"C-2", "gold"}}));

        var bestAvailableResult = await Client.Events.ChangeObjectStatusAsync(evnt.Key, new BestAvailable(2, priceModifiers: new[] {"gold"}), "foo");

        Assert.Equal(new[] {"C-1", "C-2"}, bestAvailableResult.Objects);
    }
}
