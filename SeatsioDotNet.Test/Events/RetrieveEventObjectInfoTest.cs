using System.Collections.Generic;
using System.Threading.Tasks;
using SeatsioDotNet.EventReports;
using SeatsioDotNet.Events;
using Xunit;

namespace SeatsioDotNet.Test.Events;

public class RetrieveEventObjectInfoTest : SeatsioClientTest
{
    [Fact]
    public async Task Test()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey);

        var objectInfo = await Client.Events.RetrieveObjectInfoAsync(evnt.Key, "A-1");

        Assert.Equal(EventObjectInfo.Free, objectInfo.Status);
        Assert.True(objectInfo.ForSale);
    }

    [Fact]
    public async Task PriceModifier()
    {
        var chartKey = CreateTestChart();
        var evnt = await Client.Events.CreateAsync(chartKey, new CreateEventParams()
            .WithPriceModifiers(new[] {new PriceModifier("gold", "Gold")})
            .WithObjectPriceModifiers(new Dictionary<string, string> {{"A-1", "gold"}}));

        var objectInfo = await Client.Events.RetrieveObjectInfoAsync(evnt.Key, "A-1");
        var objectInfoWithoutPriceModifier = await Client.Events.RetrieveObjectInfoAsync(evnt.Key, "A-2");

        Assert.Equal("gold", objectInfo.PriceModifierKey);
        Assert.Equal("Gold", objectInfo.PriceModifierName);
        Assert.Null(objectInfoWithoutPriceModifier.PriceModifierKey);
        Assert.Null(objectInfoWithoutPriceModifier.PriceModifierName);
    }
}
