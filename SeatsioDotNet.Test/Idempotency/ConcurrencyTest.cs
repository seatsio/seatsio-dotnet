using System.Linq;
using System.Net;
using System.Threading.Tasks;
using SeatsioDotNet.Idempotency;
using Xunit;

namespace SeatsioDotNet.Test.Idempotency;

public class ConcurrencyTest : IdempotencyTestBase
{
    [Fact]
    public async Task ConcurrentWritesOnOneClientUseTheirOwnKeys()
    {
        Handler.Always(r => FakeHandler.Json(HttpStatusCode.OK, "{}"));

        await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(() => Write())));

        Assert.Equal(50, Handler.Requests.Select(r => r.IdempotencyKey).Distinct().Count());
    }

    [Fact]
    public async Task ConcurrentAnswersOnManyRoutesKeepTheRouteMemoryWithinItsLimit()
    {
        Handler.Always(_ => Answer("executed"));

        await UpdateChartsConcurrently(SharedIdempotencyState.MaxRememberedRoutes + 100);

        Assert.Equal(SharedIdempotencyState.MaxRememberedRoutes, Client.SharedIdempotencyState.RememberedRouteCount);
        Assert.Equal(0, Client.SharedIdempotencyState.IgnoredCount);
    }

    [Fact]
    public async Task ConcurrentIgnoredAnswersAreAllCounted()
    {
        Handler.Always(r => Answer(r.RequestUri!.AbsolutePath.EndsWith("0") ? "ignored" : "executed"));

        await UpdateChartsConcurrently(100);

        Assert.Equal(10, Client.SharedIdempotencyState.IgnoredCount);
    }

    [Fact]
    public async Task AChosenKeyKeepsTheWindowOfTheEarliestWriteWhenALaterOneIsAnsweredFirst()
    {
        var keyedClient = Client.WithIdempotencyKey(System.Guid.NewGuid());
        var releaseFirst = new TaskCompletionSource();
        Handler.Then(_ =>
        {
            releaseFirst.Task.Wait();
            return Answer("executed");
        }).Then(_ => Answer("executed"));

        var first = Task.Run(() => Write(keyedClient));
        await UntilSent(1);
        Clock.Advance(System.TimeSpan.FromMinutes(1));
        await Write(keyedClient);
        releaseFirst.SetResult();
        await first;
        Clock.Advance(System.TimeSpan.FromMinutes(4) + System.TimeSpan.FromSeconds(30));

        await Assert.ThrowsAsync<SeatsioException>(() => Write(keyedClient));

        Assert.Equal(2, Handler.Count);
    }

    [Fact]
    public async Task AChosenKeyDoesNotRetryAfterTheWindowOfAnEarlierWriteStillInFlight()
    {
        var keyedClient = Client.WithIdempotencyKey(System.Guid.NewGuid());
        var releaseFirst = new TaskCompletionSource();
        Handler.Then(_ =>
        {
            releaseFirst.Task.Wait();
            return Answer("executed");
        }).Then(HttpStatusCode.TooManyRequests).Then(_ => Answer("replayed"));

        var first = Task.Run(() => Write(keyedClient));
        await UntilSent(1);
        Clock.Advance(System.TimeSpan.FromMinutes(5) - System.TimeSpan.FromMilliseconds(100));
        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write(keyedClient));
        releaseFirst.SetResult();
        await first;

        Assert.Equal(2, Handler.Count);
        Clock.Advance(System.TimeSpan.FromMilliseconds(200));
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task AChosenKeyFailsBeforeSendingWhenTheWindowOfAWriteStillInFlightHasClosed()
    {
        var keyedClient = Client.WithIdempotencyKey(System.Guid.NewGuid());
        var releaseFirst = new TaskCompletionSource();
        Handler.Then(_ =>
        {
            releaseFirst.Task.Wait();
            return Answer("executed");
        }).Then(_ => Answer("executed"));

        var first = Task.Run(() => Write(keyedClient));
        await UntilSent(1);
        Clock.Advance(IdempotencyKeyWindow.Length + System.TimeSpan.FromMilliseconds(1));
        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write(keyedClient));
        releaseFirst.SetResult();
        await first;

        Assert.Equal(1, Handler.Count);
        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task AChosenKeyKeepsTheWindowOfAWriteStillInFlightForALaterConcurrentWrite()
    {
        var keyedClient = Client.WithIdempotencyKey(System.Guid.NewGuid());
        Handler.Then(_ => Answer("executed"));
        await Write();
        var releaseFirst = new TaskCompletionSource();
        Handler.Then(_ =>
        {
            releaseFirst.Task.Wait();
            return Answer("executed");
        }).ThenThrow(FakeHandler.ConnectionReset).Then(_ => Answer("replayed"));
        Clock.BeforeSleep = _ =>
        {
            Clock.Advance(System.TimeSpan.FromMinutes(2));
            return Task.CompletedTask;
        };

        var first = Task.Run(() => Write(keyedClient));
        await UntilSent(2);
        Clock.Advance(System.TimeSpan.FromMinutes(4));
        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write(keyedClient));
        releaseFirst.SetResult();
        await first;

        Assert.Equal(3, Handler.Count);
        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task AClientDerivedFromALaterWritesKnownOutcomeKeepsTheWindowOfAnEarlierWriteStillInFlight()
    {
        var keyedClient = Client.WithIdempotencyKey(System.Guid.NewGuid());
        Client.SetMaxRetries(0);
        var releaseFirst = new TaskCompletionSource();
        Handler.Then(_ =>
        {
            releaseFirst.Task.Wait();
            return Answer("executed");
        }).Then(HttpStatusCode.TooManyRequests, FakeHandler.Errors("RATE_LIMIT_EXCEEDED"), FakeHandler.Status("executed"));

        var first = Task.Run(() => Write(keyedClient));
        await UntilSent(1);
        Clock.Advance(System.TimeSpan.FromMinutes(1));
        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write(keyedClient));
        Assert.False(e.OutcomeIsUnknown);
        var derived = Client.WithIdempotencyKey(e);
        releaseFirst.SetResult();
        await first;
        Clock.Advance(System.TimeSpan.FromMinutes(4) + System.TimeSpan.FromSeconds(1));

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Write(derived));

        Assert.Equal(2, Handler.Count);
    }

    private async Task UntilSent(int count)
    {
        while (Handler.Count < count)
        {
            await Task.Delay(5);
        }
    }

    private Task UpdateChartsConcurrently(int count)
    {
        return Task.WhenAll(Enumerable.Range(0, count).Select(i => Task.Run(() => Client.Charts.UpdateAsync("chart-" + i, "name"))));
    }

    private static System.Net.Http.HttpResponseMessage Answer(string status)
    {
        var response = FakeHandler.Json(HttpStatusCode.OK, "{}");
        FakeHandler.Status(status)(response);
        return response;
    }
}
