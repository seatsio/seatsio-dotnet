using System;
using System.Net;
using System.Threading.Tasks;
using Xunit;

namespace SeatsioDotNet.Test.Idempotency;

public class RetryWithSameKeyTest : IdempotencyTestBase
{
    private async Task<SeatsioException> UnknownOutcomeOnHonoringRoute()
    {
        Client.SetMaxRetries(0);
        Handler.Then(HttpStatusCode.InternalServerError, FakeHandler.Errors("BOOM"), FakeHandler.Status("executed"));
        return await Fails(() => Write());
    }

    [Fact]
    public void IsRejectedWithoutAnException()
    {
        Assert.Throws<ArgumentNullException>(() => Client.WithIdempotencyKey((SeatsioException) null));
    }

    [Fact]
    public async Task TheKeyIsNotKnownToBeHonoredWhenTheResponseDoesNotSaySo()
    {
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("executed"));
        await Write();
        Client.SetMaxRetries(0);
        Handler.Then(HttpStatusCode.InternalServerError, FakeHandler.Errors("BOOM"));

        var e = await Fails(() => Write());

        Assert.Null(e.IdempotencyKeyHonored);
        Assert.True(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task TheWindowReportsTheTimeLeft()
    {
        var e = await UnknownOutcomeOnHonoringRoute();
        Assert.Equal(IdempotencyKeyWindow.Length, e.IdempotencyKeyWindow.Remaining);

        Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(TimeSpan.FromMinutes(3), e.IdempotencyKeyWindow.Remaining);

        Clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(TimeSpan.Zero, e.IdempotencyKeyWindow.Remaining);
    }

    [Fact]
    public async Task IsRejectedWhenNotSafe()
    {
        Handler.Then(HttpStatusCode.BadRequest, FakeHandler.Errors("INVALID"));
        var e = await Fails(() => Write());

        var thrown = Assert.Throws<ArgumentException>(() => Client.WithIdempotencyKey(e));
        Assert.Same(e, thrown.InnerException);
    }

    [Fact]
    public async Task ReusesTheKeyAndTheWindowOfTheOriginalRequest()
    {
        var e = await UnknownOutcomeOnHonoringRoute();
        Assert.True(e.IsSafeToRetryWithSameKey);
        Clock.Advance(TimeSpan.FromMinutes(4));
        Handler.Then(HttpStatusCode.Conflict, FakeHandler.Errors("IDEMPOTENCY_KEY_IN_USE"), r => Clock.Advance(TimeSpan.FromMinutes(1)));

        Client.SetMaxRetries(5);
        var retry = await Fails(() => Write(Client.WithIdempotencyKey(e)));

        Assert.Equal(e.IdempotencyKey.ToString(), Handler.Requests[1].IdempotencyKey);
        // the window of the original request closes before a retry could finish
        Assert.Equal(2, Handler.Count);
        Assert.True(retry.IsSafeToRetryWithSameKey);
        Clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.False(retry.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task FailsBeforeSendingWhenTheWindowHasClosed()
    {
        var e = await UnknownOutcomeOnHonoringRoute();
        var retryClient = Client.WithIdempotencyKey(e);
        Clock.Advance(TimeSpan.FromMinutes(6));

        Assert.False(e.IsSafeToRetryWithSameKey);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Write(retryClient));
        Assert.Equal(1, Handler.Count);
    }

    [Fact]
    public async Task A429IsSafeToRetryBecauseItWasRejectedBeforeRunning()
    {
        Client.SetMaxRetries(0);
        Handler.Then(HttpStatusCode.TooManyRequests, "{}");

        var e = await Fails(() => Write());

        Assert.False(e.OutcomeIsUnknown);
        Assert.True(e.IsSafeToRetryWithSameKey);
        Assert.Null(e.IdempotencyKeyWindow);
    }

    [Fact]
    public async Task AReplayedAnswerIsNotSafeToRetry()
    {
        Handler.Then(HttpStatusCode.BadRequest, FakeHandler.Errors("INVALID"), FakeHandler.Status("replayed"));

        var e = await Fails(() => Write());

        Assert.True(e.Replayed);
        Assert.True(e.IdempotencyKeyHonored);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task ReadsAreNeverSafeToRetryWithAKey()
    {
        Handler.Then(HttpStatusCode.InternalServerError, "{}");

        var e = await Fails(() => Read());

        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
        Assert.Null(e.IdempotencyKey);
    }
}
