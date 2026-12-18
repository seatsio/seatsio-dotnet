using System;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using Xunit;
using static SeatsioDotNet.Test.Retries.FakeServer;

namespace SeatsioDotNet.Test.Retries;

#pragma warning disable CS0618
public class SeatsioMessageHandlerTest : RetryTestBase
{
    [Fact]
    public async Task TheHandlerDoesNotRetryOnTopOfTheClient()
    {
        Server.Enqueue(ExecutedServerError()).Enqueue(Ok());
        var client = Client(httpClient: new HttpClient(new SeatsioMessageHandler(0)));

        await client.Charts.MoveToArchiveAsync("chart1");

        Assert.Equal(2, Server.RequestCount);
        Assert.Single(Clock.Sleeps);
    }

    [Fact]
    public async Task TheHandlerDoesNotFollowARedirectOnAWrite()
    {
        Server.Enqueue(Redirect(Server.Url + "/elsewhere")).Always(Ok());
        var client = Client(httpClient: new HttpClient(new SeatsioMessageHandler(0)));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => client.Charts.MoveToArchiveAsync("chart1"));

        Assert.Equal(1, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
    }

    [Fact]
    public void TheObsoleteMessageSaysToSetAConnectTimeout()
    {
        var message = typeof(SeatsioMessageHandler).GetCustomAttribute<ObsoleteAttribute>()!.Message;

        Assert.Contains("ConnectTimeout", message);
    }
}
