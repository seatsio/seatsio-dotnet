using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace SeatsioDotNet.Test.Retries;

public class RetryBackoffTest : RetryTestBase
{
    [Fact]
    public async Task EachWaitIsBetweenHalfAndAllOfTheExponentialBackoff()
    {
        for (var run = 0; run < 20; run++)
        {
            using var server = new FakeServer();
            var clock = new FakeClock();
            server.Enqueue(FakeServer.RateLimited(), 5).Enqueue(FakeServer.Ok());
            var client = new SeatsioClient("secretKey", null, server.Url, null, clock);

            await client.Events.RetrieveAsync("event1");

            Assert.Equal(5, clock.Sleeps.Count);
            var backoff = 400.0;
            foreach (var sleep in clock.Sleeps)
            {
                Assert.InRange(sleep.TotalMilliseconds, backoff / 2, backoff);
                backoff *= 2;
            }
        }
    }

    [Fact]
    public async Task ARetryAfterHeaderLengthensTheWait()
    {
        Server.Enqueue(FakeServer.RateLimited(("Retry-After", "7"))).Enqueue(FakeServer.Ok());

        await Post(RestClient());

        Assert.Equal(new[] { TimeSpan.FromSeconds(7) }, Clock.Sleeps);
    }

    [Fact]
    public async Task ARetryAfterHeaderShorterThanTheBackoffDoesNotShortenTheWait()
    {
        Server.Enqueue(FakeServer.RateLimited(), 3).Enqueue(FakeServer.RateLimited(("Retry-After", "1"))).Enqueue(FakeServer.Ok());

        await Post(RestClient());

        Assert.InRange(Clock.Sleeps[3].TotalMilliseconds, 1600, 3200);
    }

    [Fact]
    public async Task TheWaitsOfOneRequestAddUpToAtMostSixtySeconds()
    {
        Server.Always(FakeServer.RateLimited(("Retry-After", "20")));

        var e = await Assert.ThrowsAsync<RateLimitExceededException>(() => Post(RestClient()));

        Assert.Equal(new[] { TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(20) }, Clock.Sleeps);
        Assert.Equal(4, Server.RequestCount);
        Assert.Equal("RATE_LIMIT_EXCEEDED", e.Errors[0].Code);
    }

    [Fact]
    public async Task NoRetryIsSentOnceTheWaitsAddUpToSixtySeconds()
    {
        Server.Enqueue(FakeServer.RateLimited(("Retry-After", "20")), 3).Always(FakeServer.RateLimited());

        await Assert.ThrowsAsync<RateLimitExceededException>(() => Post(RestClient()));

        Assert.Equal(new[] { TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(20) }, Clock.Sleeps);
        Assert.Equal(4, Server.RequestCount);
    }

    [Fact]
    public async Task TheLastWaitIsCutShortSoThatTheWaitsAddUpToSixtySeconds()
    {
        Server.Enqueue(FakeServer.RateLimited(("Retry-After", "20")), 2)
            .Enqueue(FakeServer.RateLimited(("Retry-After", "15")))
            .Enqueue(FakeServer.RateLimited(("Retry-After", "4")))
            .Always(FakeServer.RateLimited());

        await Assert.ThrowsAsync<RateLimitExceededException>(() => Post(RestClient()));

        Assert.Equal(new[] { 20, 20, 15, 4, 1 }.Select(s => TimeSpan.FromSeconds(s)), Clock.Sleeps);
    }

    [Fact]
    public async Task GivesUpInsteadOfRetryingBeforeRetryAfterWhenTheSixtySecondsAreNearlyUsedUp()
    {
        Server.Always(FakeServer.RateLimited(("Retry-After", "25")));

        await Assert.ThrowsAsync<RateLimitExceededException>(() => Post(RestClient()));

        Assert.Equal(new[] { TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(25) }, Clock.Sleeps);
        Assert.Equal(3, Server.RequestCount);
    }

    [Fact]
    public async Task ARetryAfterHeaderOfThirtySecondsIsWaitedFor()
    {
        Server.Enqueue(FakeServer.RateLimited(("Retry-After", "30"))).Enqueue(FakeServer.Ok());

        await Post(RestClient());

        Assert.Equal(new[] { TimeSpan.FromSeconds(30) }, Clock.Sleeps);
    }

    [Theory]
    [InlineData("31")]
    [InlineData("86400")]
    [InlineData("99999999999999999999")]
    [InlineData("100000000000000000000000000000")]
    public async Task ARetryAfterHeaderOfMoreThanThirtySecondsFailsRightAway(string retryAfter)
    {
        Server.Enqueue(FakeServer.RateLimited(("Retry-After", retryAfter)));

        await Assert.ThrowsAsync<RateLimitExceededException>(() => Post(RestClient()));

        Assert.Equal(1, Server.RequestCount);
        Assert.Empty(Clock.Sleeps);
    }

    [Fact]
    public async Task AnUnparsableRetryAfterHeaderIsIgnored()
    {
        Server.Enqueue(FakeServer.RateLimited(("Retry-After", "soon"))).Enqueue(FakeServer.Ok());

        await Post(RestClient());

        Assert.InRange(Assert.Single(Clock.Sleeps).TotalMilliseconds, 200, 400);
    }

    [Fact]
    public async Task ARateLimitedReadIsRetriedAndFailsWithRateLimitExceededAfterMaxRetries()
    {
        Server.Always(FakeServer.RateLimited());

        var e = await Assert.ThrowsAsync<RateLimitExceededException>(() => Get(RestClient(3)));

        Assert.Equal(4, Server.RequestCount);
        Assert.Equal("RATE_LIMIT_EXCEEDED", e.Errors[0].Code);
    }
}
