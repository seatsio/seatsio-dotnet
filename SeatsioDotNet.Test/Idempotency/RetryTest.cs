using System;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace SeatsioDotNet.Test.Idempotency;

public class RetryTest : IdempotencyTestBase
{
    [Fact]
    public async Task RetriesA429FiveTimesWithBackoffForReadsAndWrites()
    {
        Handler.Always(_ => FakeHandler.Json(HttpStatusCode.TooManyRequests, FakeHandler.Errors("RATE_LIMIT_EXCEEDED")));

        Assert.IsType<RateLimitExceededException>(await Assert.ThrowsAnyAsync<SeatsioException>(() => Read()));
        Assert.IsType<RateLimitExceededException>(await Assert.ThrowsAnyAsync<SeatsioException>(() => Write()));

        Assert.Equal(12, Handler.Count);
        var expected = new[] { 200, 400, 800, 1600, 3200 }.Select(ms => TimeSpan.FromMilliseconds(ms));
        Assert.Equal(expected.Concat(expected), Clock.Sleeps);
    }

    [Fact]
    public async Task UsesEqualJitter()
    {
        Clock.JitterFunction = max => max;
        Handler.Then(HttpStatusCode.TooManyRequests).Then(HttpStatusCode.TooManyRequests).Then(HttpStatusCode.OK);

        await Read();

        Assert.Equal(new[] { TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(800) }, Clock.Sleeps);
    }

    [Fact]
    public async Task MaxRetriesZeroMeansOneAttemptAndIsSharedWithDerivedClients()
    {
        var derived = Client.WithIdempotencyKey(Guid.NewGuid());
        Client.SetMaxRetries(0);
        Handler.Always(_ => FakeHandler.Json(HttpStatusCode.TooManyRequests, "{}"));

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Write(derived));

        Assert.Equal(1, Handler.Count);
    }

    [Fact]
    public async Task MaxRetriesSetOnADerivedClientAlsoApplyToItsParent()
    {
        Client.WithIdempotencyKey(Guid.NewGuid()).SetMaxRetries(0);
        Handler.Always(_ => FakeHandler.Json(HttpStatusCode.TooManyRequests, "{}"));

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(1, Handler.Count);
    }

    [Theory]
    [InlineData("3", 3000)]
    [InlineData(" 2 ", 2000)]
    [InlineData("120", 30000)]
    [InlineData("Wed, 21 Oct 2015 07:28:00 GMT", 200)]
    [InlineData("nonsense", 200)]
    [InlineData("-5", 200)]
    public async Task HonorsRetryAfterWhenLongerThanTheBackoff(string retryAfter, int expectedMs)
    {
        Handler.Then(HttpStatusCode.TooManyRequests, "{}", r => r.Headers.TryAddWithoutValidation("Retry-After", retryAfter))
            .Then(HttpStatusCode.OK);

        await Write();

        Assert.Equal(TimeSpan.FromMilliseconds(expectedMs), Clock.Sleeps.Single());
    }

    [Fact]
    public async Task ACancellationDuringARequestStopsRetryingAndTheWriteMayHaveRun()
    {
        using var cancellation = new CancellationTokenSource();
        Handler.Always(_ =>
        {
            cancellation.Cancel();
            throw new TaskCanceledException("cancelled", null, cancellation.Token);
        });

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Client.Charts.CreateAsync(cancellationToken: cancellation.Token));

        Assert.Equal(1, Handler.Count);
        Assert.IsType<SeatsioTimeoutException>(e);
        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public void NegativeMaxRetriesAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Client.SetMaxRetries(-1));
    }

    [Fact]
    public async Task RetriesAKeyInUseConflict()
    {
        Handler.Then(HttpStatusCode.Conflict, FakeHandler.Errors("IDEMPOTENCY_KEY_IN_USE", "OTHER")).Then(HttpStatusCode.OK);

        await Write();

        Assert.Equal(2, Handler.Count);
    }

    [Fact]
    public async Task DoesNotRetryOtherConflicts()
    {
        Handler.Then(HttpStatusCode.Conflict, FakeHandler.Errors("OTHER", "IDEMPOTENCY_KEY_IN_USE"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(1, Handler.Count);
        Assert.False(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task DoesNotRetryAKeyInUseConflictThatIsNotJson()
    {
        Handler.Then(_ => new HttpResponseMessageBuilder(HttpStatusCode.Conflict, FakeHandler.Errors("IDEMPOTENCY_KEY_IN_USE"), "text/plain").Build());

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(1, Handler.Count);
    }

    [Fact]
    public async Task DoesNotRetry5xxButReportsTheOutcomeAsUnknown()
    {
        Handler.Then(HttpStatusCode.InternalServerError, FakeHandler.Errors("BOOM"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(1, Handler.Count);
        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task ExhaustedKeyInUseRetriesAreSafeToRetryWhenTheKeyIsHonored()
    {
        Handler.Always(_ =>
        {
            var response = FakeHandler.Json(HttpStatusCode.Conflict, FakeHandler.Errors("IDEMPOTENCY_KEY_IN_USE"));
            FakeHandler.Status("in-use")(response);
            return response;
        });

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(6, Handler.Count);
        Assert.True(e.OutcomeIsUnknown);
        Assert.True(e.IdempotencyKeyHonored);
        Assert.True(e.IsSafeToRetryWithSameKey);
        Assert.NotNull(e.IdempotencyKeyWindow);
    }

    [Fact]
    public async Task ARetryThatWouldEndAfterTheWindowIsNotAttemptedOnceTheWriteMayHaveRun()
    {
        Handler.Then(HttpStatusCode.Conflict, FakeHandler.Errors("IDEMPOTENCY_KEY_IN_USE"), r => Clock.Advance(TimeSpan.FromMinutes(5)))
            .Then(HttpStatusCode.OK);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(1, Handler.Count);
        Assert.Empty(Clock.Sleeps);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task ARetryIsNotSentWhenTheBackoffEndsLateAfterTheWindowClosed()
    {
        Handler.Then(HttpStatusCode.Conflict, FakeHandler.Errors("IDEMPOTENCY_KEY_IN_USE"),
                r => Clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1)))
            .Then(HttpStatusCode.OK);
        Clock.BeforeSleep = _ =>
        {
            Clock.Advance(TimeSpan.FromSeconds(2));
            return Task.CompletedTask;
        };

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(1, Handler.Count);
        Assert.Single(Clock.Sleeps);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task AWriteThatMayHaveRunIsNotRetriedWhenAnIgnoredAnswerArrivesDuringTheBackoff()
    {
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("executed"));
        await Write();
        Handler.ThenThrow(FakeHandler.ConnectionReset)
            .Then(HttpStatusCode.OK, "{}", FakeHandler.Status("ignored"))
            .Then(HttpStatusCode.OK, "{}", FakeHandler.Status("replayed"));
        var answeredDuringBackoff = false;
        Clock.BeforeSleep = async _ =>
        {
            if (!answeredDuringBackoff)
            {
                answeredDuringBackoff = true;
                await Client.Events.CreateAsync("chartKey");
            }
        };

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(3, Handler.Count);
        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task AWriteThatMayHaveRunIsNotRetriedAfterARetryableAnswerSaysTheKeyWasIgnored()
    {
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("executed"));
        await Write();
        Handler.ThenThrow(FakeHandler.ConnectionReset)
            .Then(HttpStatusCode.TooManyRequests, FakeHandler.Errors("RATE_LIMIT_EXCEEDED"), FakeHandler.Status("ignored"))
            .Then(HttpStatusCode.OK, "{}", FakeHandler.Status("replayed"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(3, Handler.Count);
        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task ACancellationDuringTheBackoffStopsRetryingAndThrowsTheLastError()
    {
        using var cts = new CancellationTokenSource();
        Clock.BeforeSleep = _ =>
        {
            cts.Cancel();
            return Task.CompletedTask;
        };
        Handler.Always(_ => FakeHandler.Json(HttpStatusCode.TooManyRequests, "{}"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Client.Charts.CreateAsync(cancellationToken: cts.Token));

        Assert.IsType<RateLimitExceededException>(e);
        Assert.Equal(1, Handler.Count);
    }
}

internal sealed class HttpResponseMessageBuilder
{
    private readonly HttpStatusCode _status;
    private readonly string _body;
    private readonly string _contentType;

    public HttpResponseMessageBuilder(HttpStatusCode status, string body, string contentType)
    {
        _status = status;
        _body = body;
        _contentType = contentType;
    }

    public System.Net.Http.HttpResponseMessage Build()
    {
        var response = new System.Net.Http.HttpResponseMessage(_status);
        if (_body != null)
        {
            response.Content = new System.Net.Http.ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(_body));
            if (_contentType != null)
            {
                response.Content.Headers.TryAddWithoutValidation("Content-Type", _contentType);
            }
        }

        return response;
    }
}
