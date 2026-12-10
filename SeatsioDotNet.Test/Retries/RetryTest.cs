using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using RestSharp;
using SeatsioDotNet.Util;
using Xunit;

namespace SeatsioDotNet.Test.Retries;

public class RetryTest : RetryTestBase
{
    [Fact]
    public async Task AServerErrorOnAWriteIsRetriedWithTheSameKey()
    {
        Server.Enqueue(FakeServer.ServerError()).Enqueue(FakeServer.Ok("{\"ok\": true}"));

        var response = await Post(RestClient());

        Assert.Equal("{\"ok\": true}", response);
        AssertOneKeyForAllAttempts(2);
    }

    [Fact]
    public async Task AWriteThatKeepsGettingServerErrorsHasAnUnknownOutcome()
    {
        Server.Enqueue(FakeServer.ServerError(), 3);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient(2)));

        Assert.Equal(3, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
        Assert.Equal(Server.Requests[0].IdempotencyKey, e.IdempotencyKey.ToString());
        Assert.Equal("INTERNAL_ERROR", e.Errors[0].Code);
    }

    [Fact]
    public async Task AServerErrorOnAReadIsRetried()
    {
        Server.Enqueue(FakeServer.ServerError()).Enqueue(FakeServer.Ok());

        await Get(RestClient());

        Assert.Equal(2, Server.RequestCount);
    }

    [Fact]
    public async Task AReadNeverHasAnUnknownOutcome()
    {
        Server.Enqueue(FakeServer.ServerError());

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Get(RestClient(0)));

        Assert.False(e.OutcomeIsUnknown);
        Assert.Null(e.IdempotencyKey);
    }

    [Fact]
    public async Task AKeyInUseIsRetriedWithTheSameKey()
    {
        Server.Enqueue(FakeServer.KeyInUse()).Enqueue(FakeServer.Ok());

        await Post(RestClient());

        AssertOneKeyForAllAttempts(2);
    }

    [Fact]
    public async Task AWriteWhoseKeyStaysInUseHasAnUnknownOutcome()
    {
        Server.Enqueue(FakeServer.KeyInUse(), 3);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient(2)));

        Assert.Equal(3, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task AnotherConflictIsNotRetriedAndItsOutcomeIsKnown()
    {
        Server.Enqueue(FakeServer.Errors(409, "EVENT_KEY_ALREADY_EXISTS"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(1, Server.RequestCount);
        Assert.False(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task AClientErrorIsNotRetriedAndItsOutcomeIsKnown()
    {
        Server.Enqueue(FakeServer.Errors(400, "CHART_NOT_FOUND"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(1, Server.RequestCount);
        Assert.False(e.OutcomeIsUnknown);
        Assert.Equal("CHART_NOT_FOUND", e.Errors[0].Code);
    }

    [Fact]
    public async Task ARateLimitedWriteHasAKnownOutcome()
    {
        Server.Enqueue(FakeServer.RateLimited());

        var e = await Assert.ThrowsAsync<RateLimitExceededException>(() => Post(RestClient(0)));

        Assert.False(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task ARateLimitedResponseWithoutAnErrorCodeIsARateLimitExceededException()
    {
        Server.Enqueue(FakeServer.Json(429, "{}"));

        await Assert.ThrowsAsync<RateLimitExceededException>(() => Get(RestClient(0)));
    }

    [Fact]
    public async Task ARedirectOnAWriteIsNotFollowedAndHasAnUnknownOutcome()
    {
        Server.Enqueue(FakeServer.Redirect(Server.Url + "/elsewhere")).Enqueue(FakeServer.Ok());

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(1, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task ARedirectOnAReadIsFollowed()
    {
        Server.Enqueue(FakeServer.Redirect(Server.Url + "/elsewhere")).Enqueue(FakeServer.Ok());

        await Get(RestClient());

        Assert.Equal("/elsewhere", Server.Requests[1].Path);
    }

    [Fact]
    public async Task AWriteRedirectedByTheCallersHttpClientHasAnUnknownOutcome()
    {
        Server.Enqueue(FakeServer.Redirect(Server.Url + "/elsewhere")).Enqueue(FakeServer.Ok());
        var client = new SeatsioClient("secretKey", null, Server.Url, new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = true }), Clock);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => client.Charts.MoveToArchiveAsync("chart1"));

        Assert.True(e.OutcomeIsUnknown);
        Assert.Contains("AllowAutoRedirect", e.Message);
        Assert.Empty(Clock.Sleeps);
    }

    [Fact]
    public async Task AWriteThatIsNeverSentIsRetriedAndHasAKnownOutcome()
    {
        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient(2, FakeServer.UrlNobodyListensOn())));

        Assert.Equal(2, Clock.Sleeps.Count);
        Assert.False(e.OutcomeIsUnknown);
        Assert.NotNull(e.IdempotencyKey);
        Assert.IsType<HttpRequestException>(e.InnerException);
    }

    [Fact]
    public async Task AWriteWhoseConnectTimesOutIsRetriedAndHasAKnownOutcome()
    {
        var client = ClientThatThrows(() => new TaskCanceledException("connect", new TimeoutException("connect timed out")));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(client));

        Assert.Equal(2, Clock.Sleeps.Count);
        Assert.False(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task AWriteWhoseRequestTimesOutHasAnUnknownOutcome()
    {
        var client = ClientThatThrows(() => new TaskCanceledException("request", new TimeoutException("request timed out", new TaskCanceledException())));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(client));

        Assert.Equal(2, Clock.Sleeps.Count);
        Assert.True(e.OutcomeIsUnknown);
    }

    private SeatsioRestClient ClientThatThrows(Func<Exception> failure)
    {
        return new SeatsioRestClient(new RestClientOptions(Server.Url), new HttpClient(new ThrowingHandler(failure)), 2, Clock, null);
    }

    private sealed class ThrowingHandler(Func<Exception> failure) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            throw failure();
        }
    }

    [Fact]
    public async Task ADownloadIsRetried()
    {
        Server.Enqueue(FakeServer.ServerError()).Enqueue(FakeServer.Json(200, "a,b"));

        var stream = await RestClient().DownloadStreamAsync(new RestRequest("/"));

        Assert.Equal("a,b", await new System.IO.StreamReader(stream).ReadToEndAsync());
        Assert.Equal(2, Server.RequestCount);
    }

    [Fact]
    public async Task AFailedDownloadReturnsNull()
    {
        Server.Enqueue(FakeServer.ServerError());

        var stream = await RestClient(0).DownloadStreamAsync(new RestRequest("/"));

        Assert.Null(stream);
    }

    [Fact]
    public async Task AFailedDownloadThrowsWithThrowOnAnyError()
    {
        Server.Enqueue(FakeServer.ServerError(), 2);
        var client = new SeatsioRestClient(new RestClientOptions(Server.Url) { ThrowOnAnyError = true }, SeatsioRestClient.CreateHttpClient(), 1, Clock, null);

        await Assert.ThrowsAnyAsync<SeatsioException>(() => client.DownloadStreamAsync(new RestRequest("/")));

        Assert.Equal(2, Server.RequestCount);
    }

    [Fact]
    public async Task AReadThatIsNeverSentIsRetried()
    {
        await Assert.ThrowsAnyAsync<SeatsioException>(() => Get(RestClient(2, FakeServer.UrlNobodyListensOn())));

        Assert.Equal(2, Clock.Sleeps.Count);
    }

    public static IEnumerable<object[]> LostResponses() => FakeServer.LostResponses();

    [Theory]
    [MemberData(nameof(LostResponses))]
    public async Task ALostResponseOnAWriteIsRetriedWithTheSameKey(string lost)
    {
        Server.Enqueue(FakeServer.LostResponse(lost)).Enqueue(FakeServer.Ok());

        await Post(RestClient());

        AssertOneKeyForAllAttempts(2);
    }

    [Theory]
    [MemberData(nameof(LostResponses))]
    public async Task ALostResponseOnAReadIsRetried(string lost)
    {
        Server.Enqueue(FakeServer.LostResponse(lost)).Always(FakeServer.Ok());

        await Get(RestClient());

        Assert.Equal(2, Server.RequestCount);
        // SocketsHttpHandler resends a read without a body by itself when the connection closes before the answer
        if (lost == "truncated body")
        {
            Assert.Single(Clock.Sleeps);
        }
    }

    [Theory]
    [MemberData(nameof(LostResponses))]
    public async Task AWriteWhoseResponsesKeepGettingLostHasAnUnknownOutcome(string lost)
    {
        Server.Enqueue(FakeServer.LostResponse(lost), 3);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient(2)));

        Assert.Equal(3, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
        Assert.NotNull(e.IdempotencyKey);
        Assert.NotNull(e.InnerException);
    }

    [Theory]
    [MemberData(nameof(LostResponses))]
    public async Task TheHttpLibraryDoesNotResendAWriteByItself(string lost)
    {
        Server.Enqueue(FakeServer.LostResponse(lost)).Enqueue(FakeServer.Ok());

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient(0)));

        await Task.Delay(200);
        Assert.Equal(1, Server.RequestCount);
    }

    // SocketsHttpHandler resends a request without a body by itself when a reused connection closes before the
    // answer arrives.
    [Theory]
    [InlineData("Post")]
    [InlineData("Delete")]
    public async Task TheHttpLibraryDoesNotResendAWriteWithoutABodyOnAReusedConnection(string method)
    {
        Server.Enqueue(FakeServer.Ok()).Enqueue(FakeServer.ClosesWithoutAnswer()).Always(FakeServer.Ok());
        var client = RestClient(0);
        await Send(client, Method.Get, null);

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Send(client, Enum.Parse<Method>(method), null));

        await Task.Delay(200);
        Assert.Equal(2, Server.RequestCount);
    }

    [Fact]
    public async Task AWriteWhoseResponseTimesOutIsRetriedWithTheSameKey()
    {
        Server.Enqueue(FakeServer.AnswersAfter(TimeSpan.FromSeconds(2))).Enqueue(FakeServer.Ok());

        await Post(RestClient(timeout: TimeSpan.FromMilliseconds(200)));

        AssertOneKeyForAllAttempts(2);
    }

    [Fact]
    public async Task AWriteWhoseResponsesKeepTimingOutHasAnUnknownOutcome()
    {
        Server.Enqueue(FakeServer.AnswersAfter(TimeSpan.FromSeconds(2)), 2);

        var e = await Assert.ThrowsAsync<SeatsioTimeoutException>(() => Post(RestClient(1, timeout: TimeSpan.FromMilliseconds(200))));

        Assert.Equal(2, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
        Assert.IsAssignableFrom<OperationCanceledException>(e.InnerException);
    }

    [Fact]
    public async Task AServerErrorFollowedByARefusedConnectionKeepsTheOutcomeUnknown()
    {
        Server.Enqueue(FakeServer.ServerError());
        Clock.OnSleep = Server.Dispose;

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient(2)));

        Assert.Equal(2, Clock.Sleeps.Count);
        Assert.IsType<HttpRequestException>(e.InnerException);
        Assert.True(e.OutcomeIsUnknown);
    }

    [Theory]
    [MemberData(nameof(LostResponses))]
    public async Task ALostResponseFollowedByRateLimitingKeepsTheOutcomeUnknown(string lost)
    {
        Server.Enqueue(FakeServer.LostResponse(lost)).Enqueue(FakeServer.RateLimited(("Retry-After", "60")));

        var e = await Assert.ThrowsAsync<RateLimitExceededException>(() => Post(RestClient()));

        Assert.Equal(2, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task AServerErrorFollowedByAClientErrorHasAKnownOutcome()
    {
        Server.Enqueue(FakeServer.ServerError()).Enqueue(FakeServer.Errors(400, "CHART_NOT_FOUND"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(2, Server.RequestCount);
        Assert.False(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task AClientWithAnIdempotencyKeyKeepsMaxRetries()
    {
        Server.Enqueue(FakeServer.ServerError()).Enqueue(FakeServer.Ok());
        var client = Client().SetMaxRetries(0).WithIdempotencyKey(Guid.NewGuid());

        await Assert.ThrowsAnyAsync<SeatsioException>(() => client.Charts.MoveToArchiveAsync("chart1"));

        Assert.Equal(1, Server.RequestCount);
    }

    [Fact]
    public void MaxRetriesCannotBeNegative()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Client().SetMaxRetries(-1));
    }

    [Fact]
    public async Task NoRetryStartsMoreThanFiveMinutesAfterTheCallStarted()
    {
        Server.Always(FakeServer.ServerError());

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient(100)));

        Assert.InRange(Clock.Sleeps.Count, 1, 99);
        Assert.True(Clock.Sleeps.Aggregate(TimeSpan.Zero, (a, b) => a + b) <= TimeSpan.FromMinutes(5));
        Assert.True(e.OutcomeIsUnknown);
    }

    public static IEnumerable<object[]> RetryableReplies() => new[]
    {
        new object[] { "server error" },
        new object[] { "key in use" },
        new object[] { "rate limited" },
        new object[] { "closes without answer" },
        new object[] { "truncated body" }
    };

    [Theory]
    [MemberData(nameof(RetryableReplies))]
    public async Task MaxRetriesZeroTurnsOffEveryRetry(string name)
    {
        var reply = name switch
        {
            "server error" => FakeServer.ServerError(),
            "key in use" => FakeServer.KeyInUse(),
            "rate limited" => FakeServer.RateLimited(),
            _ => FakeServer.LostResponse(name)
        };
        Server.Enqueue(reply).Enqueue(FakeServer.Ok());

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient(0)));

        Assert.Equal(1, Server.RequestCount);
        Assert.Empty(Clock.Sleeps);
    }

    [Fact]
    public async Task MaxRetriesZeroAlsoTurnsOffRetryingAWriteThatIsNeverSent()
    {
        await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient(0, FakeServer.UrlNobodyListensOn())));

        Assert.Empty(Clock.Sleeps);
    }

    [Fact]
    public async Task SetMaxRetriesZeroOnTheClientTurnsOffRetries()
    {
        Server.Enqueue(FakeServer.ServerError()).Enqueue(FakeServer.Ok());

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Client().SetMaxRetries(0).Charts.MoveToArchiveAsync("chart1"));

        Assert.Equal(1, Server.RequestCount);
    }

    [Fact]
    public async Task CancellingDuringTheWaitStopsRetryingAndThrowsTheLastFailure()
    {
        using var cancellation = new CancellationTokenSource();
        Server.Always(FakeServer.ServerError());
        Clock.BeforeSleep = cancellation.Cancel;

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Client().Charts.MoveToArchiveAsync("chart1", cancellation.Token));

        Assert.Equal(1, Server.RequestCount);
        Assert.Empty(Clock.Sleeps);
        Assert.Equal("INTERNAL_ERROR", e.Errors[0].Code);
        Assert.True(e.OutcomeIsUnknown);
        Assert.True(cancellation.IsCancellationRequested);
    }

    [Fact]
    public async Task CancellingDuringAnAttemptStopsRetrying()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        Server.Enqueue(FakeServer.AnswersAfter(TimeSpan.FromSeconds(2))).Always(FakeServer.Ok());

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Client().Charts.MoveToArchiveAsync("chart1", cancellation.Token));

        Assert.Equal(1, Server.RequestCount);
        Assert.Empty(Clock.Sleeps);
        Assert.True(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task TheCallersInterceptorsRunOncePerAttempt()
    {
        Server.Enqueue(FakeServer.ServerError()).Enqueue(FakeServer.Ok());
        var counter = new CountingInterceptor();
        var request = new RestRequest("/", Method.Post) { Interceptors = new() { counter } };
        var client = new SeatsioRestClient(new RestClientOptions(Server.Url) { Interceptors = new() { counter } },
            SeatsioRestClient.CreateHttpClient(), 1, Clock, null);

        await client.ExecuteAsync(request);

        Assert.Equal(4, counter.Count);
    }

    private sealed class CountingInterceptor : RestSharp.Interceptors.Interceptor
    {
        public int Count;

        public override ValueTask BeforeHttpRequest(HttpRequestMessage requestMessage, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Count);
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task ARequestThatCannotBeSentIsNotRetried()
    {
        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Client("unknownProtocol://").Charts.MoveToArchiveAsync("chart1"));

        Assert.Empty(Clock.Sleeps);
        Assert.False(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task ACsvReportGoesThroughTheRetryLoop()
    {
        Server.Enqueue(FakeServer.ServerError()).Enqueue(FakeServer.Json(200, "a,b"));

        var csv = await Client().EventReports.FlatListCsvAsync("event1");

        Assert.Equal("a,b", csv);
        Assert.Equal(2, Server.RequestCount);
    }

    [Fact]
    public async Task ThrowOnAnyErrorThrowsTheFailureAfterTheRetries()
    {
        Server.Enqueue(FakeServer.ServerError(), 2);
        var client = new SeatsioRestClient(new RestClientOptions(Server.Url) { ThrowOnAnyError = true }, SeatsioRestClient.CreateHttpClient(), 1, Clock, null);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => client.ExecuteAsync(new RestRequest("/", Method.Post)));

        Assert.Equal(2, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
    }

    private void AssertOneKeyForAllAttempts(int attempts)
    {
        var keys = Server.Requests.Select(r => r.IdempotencyKey).ToList();
        Assert.Equal(attempts, keys.Count);
        Assert.NotNull(keys[0]);
        Assert.Single(keys.Distinct());
    }
}
