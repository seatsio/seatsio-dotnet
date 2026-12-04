#pragma warning disable CS0618
using System;
using System.Net.Http;
using System.Threading.Tasks;
using Xunit;

namespace SeatsioDotNet.Test.Idempotency;

public class ObsoleteMessageHandlerTest
{
    private const string UnreachableUrl = "http://127.0.0.1:1";

    private readonly FakeClock _clock = new();

    [Fact]
    public void UsingTheObsoleteSeatsioMessageHandlerOnlyWarns()
    {
        var obsolete = (ObsoleteAttribute) Attribute.GetCustomAttribute(typeof(SeatsioMessageHandler), typeof(ObsoleteAttribute))!;

        Assert.False(obsolete.IsError);
    }

    [Fact]
    public void TheObsoleteSeatsioMessageHandlerDoesNotFollowRedirects()
    {
        Assert.False(new SeatsioMessageHandler(3).AllowAutoRedirect);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task TheClientRetriesAsOftenAsTheHandlerSays(int maxRetries)
    {
        var client = ClientWith(new HttpClient(new SeatsioMessageHandler(maxRetries)));

        await Assert.ThrowsAnyAsync<SeatsioException>(() => client.Charts.CreateAsync());

        Assert.Equal(maxRetries, _clock.Sleeps.Count);
    }

    [Fact]
    public async Task TheHandlerIsFoundBehindOtherHandlers()
    {
        var client = ClientWith(new HttpClient(new PassThroughHandler { InnerHandler = new SeatsioMessageHandler(1) }));

        await Assert.ThrowsAnyAsync<SeatsioException>(() => client.Charts.CreateAsync());

        Assert.Single(_clock.Sleeps);
    }

    [Fact]
    public async Task SetMaxRetriesWinsOverTheHandler()
    {
        var client = ClientWith(new HttpClient(new SeatsioMessageHandler(0))).SetMaxRetries(2);

        await Assert.ThrowsAnyAsync<SeatsioException>(() => client.Charts.CreateAsync());

        Assert.Equal(2, _clock.Sleeps.Count);
    }

    [Fact]
    public async Task TheHandlerOnlyAppliesToTheClientsThatUseIt()
    {
        var withHandler = ClientWith(new HttpClient(new SeatsioMessageHandler(0)));
        var withoutHandler = new SeatsioClient("secret", null, UnreachableUrl, null, _clock);

        await Assert.ThrowsAnyAsync<SeatsioException>(() => withHandler.Charts.CreateAsync());
        await Assert.ThrowsAnyAsync<SeatsioException>(() => withoutHandler.Charts.CreateAsync());

        Assert.Equal(SeatsioRestClient.DefaultMaxRetries, _clock.Sleeps.Count);
    }

    private SeatsioClient ClientWith(HttpClient httpClient) =>
        new("secret", null, UnreachableUrl, httpClient, _clock);

    private sealed class PassThroughHandler : DelegatingHandler
    {
    }
}
