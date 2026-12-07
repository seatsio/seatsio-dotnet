using System;
using System.Net;
using System.Threading.Tasks;
using Xunit;

namespace SeatsioDotNet.Test.Idempotency;

public class RetryWithSameKeyTest : IdempotencyTestBase
{
    private async Task<SeatsioException> UnknownOutcomeOnHonoringRoute(SeatsioClient client = null)
    {
        Client.SetMaxRetries(0);
        Handler.Then(HttpStatusCode.InternalServerError, FakeHandler.Errors("BOOM"), FakeHandler.Status("executed"));
        return await Assert.ThrowsAnyAsync<SeatsioException>(() => Write(client));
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

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Null(e.IdempotencyKeyHonored);
        Assert.True(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task IsRejectedWhenNotSafe()
    {
        Handler.Then(HttpStatusCode.BadRequest, FakeHandler.Errors("INVALID"));
        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        var thrown = Assert.Throws<ArgumentException>(() => Client.WithIdempotencyKey(e));
        Assert.Same(e, thrown.InnerException);
    }

    [Fact]
    public async Task AClientDerivedFromA429ThatDidNotRunDoesNotTreatItsWritesAsMayHaveRun()
    {
        Client.SetMaxRetries(0);
        Handler.Then(HttpStatusCode.TooManyRequests, FakeHandler.Errors("RATE_LIMIT_EXCEEDED"));
        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());
        Handler.Then(HttpStatusCode.BadRequest, FakeHandler.Errors("INVALID"));

        var second = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write(Client.WithIdempotencyKey(e)));

        Assert.False(second.OutcomeIsUnknown);
    }

    [Fact]
    public async Task AClientDerivedFromAnExceptionDoesNotSendOnceTheRouteNoLongerHonorsKeys()
    {
        var e = await UnknownOutcomeOnHonoringRoute();
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("ignored"));
        await Client.Events.CreateAsync("chartKey");
        Handler.Then(HttpStatusCode.OK);

        var second = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write(Client.WithIdempotencyKey(e)));

        Assert.Equal(2, Handler.Count);
        Assert.Equal(e.IdempotencyKey, second.IdempotencyKey);
        Assert.True(second.OutcomeIsUnknown);
        Assert.False(second.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task AClientDerivedFromAnExceptionDoesNotSendWhenTheRouteStopsHonoringKeysAfterTheCopyWasMade()
    {
        var e = await UnknownOutcomeOnHonoringRoute();
        var derived = Client.WithIdempotencyKey(e);
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("ignored"));
        await Client.Events.CreateAsync("chartKey");
        Handler.Then(HttpStatusCode.OK);

        var second = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write(derived));

        Assert.Equal(2, Handler.Count);
        Assert.True(second.OutcomeIsUnknown);
        Assert.False(second.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task AClientDerivedFromAnExceptionStillSendsWhenAnotherRouteWasIgnoredBeforeTheException()
    {
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("ignored"));
        await Client.Events.CreateAsync("chartKey");
        var e = await UnknownOutcomeOnHonoringRoute();
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("replayed"));

        await Write(Client.WithIdempotencyKey(e));

        Assert.Equal(3, Handler.Count);
    }

    [Fact]
    public async Task AClientDerivedFromA429ThatDidNotRunStillSendsAfterAnIgnoredAnswer()
    {
        Client.SetMaxRetries(0);
        Handler.Then(HttpStatusCode.TooManyRequests, FakeHandler.Errors("RATE_LIMIT_EXCEEDED"));
        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("ignored"));
        await Client.Events.CreateAsync("chartKey");
        Handler.Then(HttpStatusCode.OK);

        await Write(Client.WithIdempotencyKey(e));

        Assert.Equal(3, Handler.Count);
    }

    [Fact]
    public async Task AChosenKeyDoesNotRetryALaterWriteOnceTheRouteNoLongerHonorsKeys()
    {
        var keyedClient = Client.WithIdempotencyKey(Guid.NewGuid());
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("executed"));
        await Write(keyedClient);
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("ignored"));
        await Client.Events.CreateAsync("chartKey");
        Handler.Then(HttpStatusCode.TooManyRequests, FakeHandler.Errors("RATE_LIMIT_EXCEEDED")).Then(HttpStatusCode.OK);

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Write(keyedClient));

        Assert.Equal(3, Handler.Count);
    }

    [Fact]
    public async Task ReusesTheKeyOfTheOriginalRequest()
    {
        var e = await UnknownOutcomeOnHonoringRoute();
        Handler.Then(HttpStatusCode.OK);

        await Write(Client.WithIdempotencyKey(e));

        Assert.Equal(e.IdempotencyKey.ToString(), Handler.Requests[1].IdempotencyKey);
    }

    [Fact]
    public async Task RetriesWithTheSameKeyStopWhenTheOriginalWindowWouldCloseFirst()
    {
        var e = await UnknownOutcomeOnHonoringRoute();
        Clock.Advance(TimeSpan.FromMinutes(4));
        Handler.Then(HttpStatusCode.Conflict, FakeHandler.Errors("IDEMPOTENCY_KEY_IN_USE"), r => Clock.Advance(TimeSpan.FromMinutes(1)));

        Client.SetMaxRetries(5);
        var retry = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write(Client.WithIdempotencyKey(e)));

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
        var closed = await Assert.ThrowsAsync<SeatsioException>(() => Write(retryClient));
        Assert.Equal(1, Handler.Count);
        Assert.Equal(e.IdempotencyKey, closed.IdempotencyKey);
        Assert.True(closed.OutcomeIsUnknown);
        Assert.False(closed.IsSafeToRetryWithSameKey);
        Assert.Contains("window", closed.Message);
    }

    [Fact]
    public async Task RetriesWithAChosenKeyStopWhenTheWindowOfItsFirstWriteWouldCloseFirst()
    {
        var keyedClient = Client.WithIdempotencyKey(Guid.NewGuid());
        var first = await UnknownOutcomeOnHonoringRoute(keyedClient);
        Clock.Advance(TimeSpan.FromMinutes(4));
        Handler.Then(HttpStatusCode.Conflict, FakeHandler.Errors("IDEMPOTENCY_KEY_IN_USE"), r => Clock.Advance(TimeSpan.FromMinutes(1)));

        Client.SetMaxRetries(5);
        var retry = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write(keyedClient));

        Assert.Equal(2, Handler.Count);
        Assert.Same(first.IdempotencyKeyWindow, retry.IdempotencyKeyWindow);
    }

    [Fact]
    public async Task AChosenKeyFailsBeforeSendingWhenTheWindowOfItsFirstWriteHasClosed()
    {
        var keyedClient = Client.WithIdempotencyKey(Guid.NewGuid());
        await Write(keyedClient);
        Clock.Advance(TimeSpan.FromMinutes(6));

        var closed = await Assert.ThrowsAsync<SeatsioException>(() => Write(keyedClient));

        Assert.Equal(1, Handler.Count);
        Assert.True(closed.OutcomeIsUnknown);
        Assert.False(closed.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task AChosenKeyStartsItsWindowAtTheFirstWriteThatMayHaveReachedTheServer()
    {
        var keyedClient = Client.WithIdempotencyKey(Guid.NewGuid());
        Client.SetMaxRetries(0);
        Handler.ThenThrow(FakeHandler.ConnectionRefused).Then(HttpStatusCode.OK);
        await Assert.ThrowsAnyAsync<SeatsioException>(() => Write(keyedClient));
        Clock.Advance(TimeSpan.FromMinutes(6));

        await Write(keyedClient);

        Assert.Equal(2, Handler.Count);
    }

    [Fact]
    public async Task A429IsSafeToRetryBecauseItWasRejectedBeforeRunning()
    {
        Client.SetMaxRetries(0);
        Handler.Then(HttpStatusCode.TooManyRequests, "{}");

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.False(e.OutcomeIsUnknown);
        Assert.True(e.IsSafeToRetryWithSameKey);
        Assert.Null(e.IdempotencyKeyWindow);
    }

    [Fact]
    public async Task AReplayedAnswerIsNotSafeToRetry()
    {
        Handler.Then(HttpStatusCode.BadRequest, FakeHandler.Errors("INVALID"), FakeHandler.Status("replayed"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.True(e.Replayed);
        Assert.True(e.IdempotencyKeyHonored);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task AReplayedAnswerAfterALostResponseHasAKnownOutcome()
    {
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("executed"));
        await Write();
        Handler.ThenThrow(FakeHandler.ConnectionReset)
            .Then(HttpStatusCode.BadRequest, FakeHandler.Errors("INVALID"), FakeHandler.Status("replayed"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(3, Handler.Count);
        Assert.True(e.Replayed);
        Assert.False(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task AnExecutedAnswerAfterALostResponseHasAKnownOutcome()
    {
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("executed"));
        await Write();
        Handler.ThenThrow(FakeHandler.ConnectionReset)
            .Then(HttpStatusCode.BadRequest, FakeHandler.Errors("INVALID"), FakeHandler.Status("executed"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(3, Handler.Count);
        Assert.False(e.Replayed);
        Assert.False(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task AReusedAnswerOnAClientMadeFromAnExceptionHasAKnownOutcome()
    {
        var e = await UnknownOutcomeOnHonoringRoute();
        Handler.Then(HttpStatusCode.UnprocessableEntity, FakeHandler.Errors("IDEMPOTENCY_KEY_REUSED"), FakeHandler.Status("reused"));

        var reused = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write(Client.WithIdempotencyKey(e)));

        Assert.True(reused.IdempotencyKeyHonored);
        Assert.False(reused.OutcomeIsUnknown);
        Assert.False(reused.IsSafeToRetryWithSameKey);
        Assert.Null(reused.IdempotencyKeyWindow);
    }

    [Fact]
    public async Task A429IsNotSafeToRetryWhenAnEarlierAttemptMayHaveRunOnARouteNotKnownToHonorKeys()
    {
        Client.SetMaxRetries(1);
        Handler.Then(HttpStatusCode.Conflict, FakeHandler.Errors("IDEMPOTENCY_KEY_IN_USE"))
            .Then(HttpStatusCode.TooManyRequests, "{}");

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(2, Handler.Count);
        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task ReadsAreNeverSafeToRetryWithAKey()
    {
        Handler.Then(HttpStatusCode.InternalServerError, "{}");

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Read());

        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
        Assert.Null(e.IdempotencyKey);
    }
}
