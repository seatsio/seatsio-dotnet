using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Xunit;

namespace SeatsioDotNet.Test.Idempotency;

public class ConnectionFailureTest : IdempotencyTestBase
{
    [Fact]
    public async Task ReadsThatWereNeverSentAreRetried()
    {
        Handler.ThenThrow(FakeHandler.ConnectionRefused).Then(HttpStatusCode.OK);

        await Read();

        Assert.Equal(2, Handler.Count);
    }

    [Fact]
    public async Task ReadsThatMayHaveBeenSentAreNotRetried()
    {
        Handler.ThenThrow(FakeHandler.ConnectionReset);

        var e = await Fails(() => Read());

        Assert.Equal(1, Handler.Count);
        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
        Assert.Null(e.IdempotencyKey);
        Assert.StartsWith("Error while executing Get " + BaseUrl + "/charts/chartKey", e.Message);
        Assert.IsType<System.Net.Http.HttpRequestException>(e.InnerException);
    }

    [Fact]
    public async Task WritesThatWereNeverSentAreRetriedAndReportedAsNotExecuted()
    {
        Handler.Always(_ => throw FakeHandler.ConnectionRefused());

        var e = await Fails(() => Write());

        Assert.Equal(6, Handler.Count);
        Assert.False(e.OutcomeIsUnknown);
        Assert.True(e.IsSafeToRetryWithSameKey);
        Assert.Null(e.IdempotencyKeyHonored);
        Assert.Null(e.IdempotencyKeyWindow);
    }

    [Fact]
    public async Task NeverSentRetriesStopThirtySecondsAfterTheFirstAttempt()
    {
        Handler.Always(_ =>
        {
            Clock.Advance(TimeSpan.FromSeconds(12));
            throw FakeHandler.ConnectionRefused();
        });

        await Fails(() => Read());

        // attempts end at 12 s and 24.2 s; the sleep after the third (ending at 36.6 s) would pass the deadline
        Assert.Equal(3, Handler.Count);
        Assert.Equal(2, Clock.Sleeps.Count);
    }

    [Fact]
    public async Task WritesThatMayHaveRunAreNotRetriedOnAnUnknownRoute()
    {
        Handler.ThenThrow(FakeHandler.ConnectionReset);

        var e = await Fails(() => Write());

        Assert.Equal(1, Handler.Count);
        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
        Assert.NotNull(e.IdempotencyKey);
    }

    [Fact]
    public async Task WritesThatMayHaveRunAreRetriedOnARouteThatHonorsKeys()
    {
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("executed"))
            .ThenThrow(FakeHandler.ConnectionReset)
            .Then(HttpStatusCode.OK, "{}", FakeHandler.Status("replayed"));

        await Write();
        await Write();

        Assert.Equal(3, Handler.Count);
    }

    [Fact]
    public async Task ExhaustedRetriesOnARouteThatHonorsKeysAreSafeToRetryWithTheSameKey()
    {
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("executed"));
        await Write();
        Handler.Always(_ => throw FakeHandler.ConnectionReset());

        var e = await Fails(() => Write());

        Assert.Equal(7, Handler.Count);
        Assert.True(e.OutcomeIsUnknown);
        Assert.True(e.IsSafeToRetryWithSameKey);
        Assert.NotNull(e.IdempotencyKeyWindow);
    }

    [Fact]
    public async Task OneIgnoredAnswerMakesEveryRouteUntrusted()
    {
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("executed"));
        await Write();
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("ignored"));
        await Client.Events.CreateAsync("chartKey");
        Handler.ThenThrow(FakeHandler.ConnectionReset);

        var e = await Fails(() => Write());

        Assert.Equal(3, Handler.Count);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task ARequestTimeoutOfAWriteIsATimeoutWithAnUnknownOutcome()
    {
        Handler.ThenThrow(() => new TaskCanceledException("timeout", new TimeoutException()));

        var e = await Fails(() => Write());

        Assert.IsType<SeatsioTimeoutException>(e);
        Assert.Equal(1, Handler.Count);
        Assert.True(e.OutcomeIsUnknown);
    }
}

public class RealSocketConnectionFailureTest
{
    [Fact]
    public async Task ARefusedConnectionOnTheDefaultHttpStackCountsAsNeverSent()
    {
        var clock = new FakeClock();
        var client = new SeatsioClient("secret", null, "http://127.0.0.1:1", null, clock).SetMaxRetries(1);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => client.Charts.CreateAsync());

        Assert.Single(clock.Sleeps);
        Assert.False(e.OutcomeIsUnknown);
        Assert.True(e.IsSafeToRetryWithSameKey);
    }
}

public class NeverSentClassificationTest
{
    [Theory]
    [InlineData(HttpRequestError.ConnectionError, true)]
    [InlineData(HttpRequestError.NameResolutionError, true)]
    [InlineData(HttpRequestError.SecureConnectionError, true)]
    [InlineData(HttpRequestError.ResponseEnded, false)]
    [InlineData(HttpRequestError.Unknown, false)]
    public void ClassifiesHttpRequestErrors(HttpRequestError error, bool neverSent)
    {
        Assert.Equal(neverSent, SeatsioRestClient.NeverSent(new HttpRequestException(error, "x")));
    }

    [Fact]
    public void RequestsRejectedBeforeSendingWereNeverSent()
    {
        Assert.True(SeatsioRestClient.NeverSent(new NotSupportedException("scheme")));
    }

    [Fact]
    public void UnknownFailuresAndTimeoutsMayHaveBeenSent()
    {
        Assert.False(SeatsioRestClient.NeverSent(new InvalidOperationException()));
        Assert.False(SeatsioRestClient.NeverSent(new TaskCanceledException()));
        Assert.False(SeatsioRestClient.NeverSent(new System.IO.IOException()));
        Assert.False(SeatsioRestClient.NeverSent(null));
    }
}
