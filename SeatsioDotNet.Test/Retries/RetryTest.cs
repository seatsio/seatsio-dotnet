using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using RestSharp;
using SeatsioDotNet.Util;
using Xunit;
using static SeatsioDotNet.Test.Retries.FakeServer;

namespace SeatsioDotNet.Test.Retries;

public class RetryTest : RetryTestBase
{
    private static readonly TimeSpan FiveMinutes = TimeSpan.FromMinutes(5);

    [Fact]
    public async Task AServerErrorThatExecutedAWriteUnderItsKeyIsRetriedWithTheSameKey()
    {
        Server.Enqueue(ExecutedServerError()).Enqueue(Ok("{\"ok\": true}"));

        var response = await Post(RestClient());

        Assert.Equal("{\"ok\": true}", response);
        AssertOneKeyForAllAttempts(2);
    }

    [Fact]
    public async Task AWriteThatKeepsGettingServerErrorsThatExecutedItHasAnUnknownOutcome()
    {
        Server.Always(ExecutedServerError());

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(3, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
        Assert.Equal(500, e.Status);
        Assert.Equal(Server.Requests[0].IdempotencyKey, e.IdempotencyKey.ToString());
        Assert.Equal("INTERNAL_ERROR", e.Errors[0].Code);
    }

    public static IEnumerable<object[]> ServerErrorsThatDoNotSayTheWriteWasExecuted() => new[]
    {
        new object[] { "a server error without Idempotency-Key-Status" },
        new object[] { "a bad gateway" },
        new object[] { "a service unavailable from a load balancer" },
        new object[] { "a gateway timeout" },
        new object[] { "a server error marked replayed" },
        new object[] { "a server error marked ignored" },
        new object[] { "a server error marked ' Ignored '" }
    };

    private static Reply ServerErrorThatDoesNotSayTheWriteWasExecuted(string name) => name switch
    {
        "a server error without Idempotency-Key-Status" => ServerError(),
        "a bad gateway" => Html(502, "<html>Bad Gateway</html>"),
        "a service unavailable from a load balancer" => Html(503, "<html>Service Unavailable</html>"),
        "a gateway timeout" => Html(504, "<html>Gateway Timeout</html>"),
        "a server error marked replayed" => ServerError(KeyStatus("replayed")),
        "a server error marked ignored" => ServerError(KeyStatus("ignored")),
        "a server error marked ' Ignored '" => ServerError(KeyStatus(" Ignored ")),
        _ => throw new ArgumentException(name)
    };

    [Theory]
    [MemberData(nameof(ServerErrorsThatDoNotSayTheWriteWasExecuted))]
    public async Task AWriteThatGetsAServerErrorThatDoesNotSayItWasExecutedIsNotRetriedAndHasAnUnknownOutcome(string name)
    {
        Server.Enqueue(ServerErrorThatDoesNotSayTheWriteWasExecuted(name)).Always(Ok());

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(1, Server.RequestCount);
        Assert.Empty(Clock.Sleeps);
        Assert.True(e.OutcomeIsUnknown);
        Assert.NotNull(e.IdempotencyKey);
    }

    [Theory]
    [InlineData("executed")]
    [InlineData(" Executed ")]
    public async Task AServerErrorThatSaysTheWriteWasExecutedIsRetried(string status)
    {
        Server.Enqueue(ServerError(KeyStatus(status))).Enqueue(Ok());

        await Post(RestClient());

        Assert.Equal(2, Server.RequestCount);
    }

    [Fact]
    public async Task AServerErrorOnAReadIsRetried()
    {
        Server.Enqueue(ServerError()).Enqueue(Ok());

        await Get(RestClient());

        Assert.Equal(2, Server.RequestCount);
    }

    [Fact]
    public async Task AReadNeverHasAnUnknownOutcome()
    {
        Server.Enqueue(ServerError());

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Get(RestClient(0)));

        Assert.False(e.OutcomeIsUnknown);
        Assert.Null(e.IdempotencyKey);
    }

    [Fact]
    public async Task AServerErrorWithRetryAfterWaitsAtLeastThatLong()
    {
        Server.Enqueue(ServerError(KeyStatus("executed"), ("Retry-After", "7"))).Enqueue(Ok());

        await Post(RestClient());

        Assert.Equal(new[] { TimeSpan.FromSeconds(7) }, Clock.Sleeps);
    }

    [Fact]
    public async Task AKeyInUseWithRetryAfterWaitsAtLeastThatLong()
    {
        Server.Enqueue(KeyInUse(("Retry-After", "7"))).Enqueue(Ok());

        await Post(RestClient());

        Assert.Equal(new[] { TimeSpan.FromSeconds(7) }, Clock.Sleeps);
    }

    public static IEnumerable<object[]> RetryableRepliesWithALongRetryAfter() => new[]
    {
        new object[] { "a server error" },
        new object[] { "a key in use" }
    };

    [Theory]
    [MemberData(nameof(RetryableRepliesWithALongRetryAfter))]
    public async Task ARetryAfterOfMoreThanThirtySecondsIsNotWaitedFor(string name)
    {
        Server.Enqueue(name == "a server error"
            ? ServerError(KeyStatus("executed"), ("Retry-After", "3600"))
            : KeyInUse(("Retry-After", "3600")));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(1, Server.RequestCount);
        Assert.Empty(Clock.Sleeps);
        Assert.True(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task AKeyInUseIsRetriedWithTheSameKey()
    {
        Server.Enqueue(KeyInUse()).Enqueue(Ok());

        await Post(RestClient());

        AssertOneKeyForAllAttempts(2);
    }

    [Fact]
    public async Task AWriteWhoseKeyStaysInUseHasAnUnknownOutcome()
    {
        Server.Enqueue(KeyInUse(), 3);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient(2)));

        Assert.Equal(3, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task AnotherConflictIsNotRetriedAndItsOutcomeIsKnown()
    {
        Server.Enqueue(Errors(409, "EVENT_KEY_ALREADY_EXISTS"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(1, Server.RequestCount);
        Assert.False(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task AKeyInUseErrorWithoutAConflictIsNotRetriedAndItsOutcomeIsKnown()
    {
        Server.Enqueue(Errors(400, "IDEMPOTENCY_KEY_IN_USE"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(1, Server.RequestCount);
        Assert.False(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task AClientErrorIsNotRetriedAndItsOutcomeIsKnown()
    {
        Server.Enqueue(Errors(400, "CHART_NOT_FOUND"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(1, Server.RequestCount);
        Assert.False(e.OutcomeIsUnknown);
        Assert.Equal(400, e.Status);
        Assert.Equal("CHART_NOT_FOUND", e.Errors[0].Code);
    }

    [Fact]
    public async Task ARateLimitedWriteHasAKnownOutcome()
    {
        Server.Enqueue(RateLimited());

        var e = await Assert.ThrowsAsync<RateLimitExceededException>(() => Post(RestClient(0)));

        Assert.False(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task ARateLimitedResponseWithoutAnErrorCodeIsARateLimitExceededException()
    {
        Server.Enqueue(Json(429, "{}"));

        await Assert.ThrowsAsync<RateLimitExceededException>(() => Get(RestClient(0)));
    }

    [Fact]
    public async Task ARedirectOnAWriteIsNotFollowedAndHasAnUnknownOutcome()
    {
        Server.Enqueue(Redirect(Server.Url + "/elsewhere")).Enqueue(Ok());

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(1, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
        Assert.Equal(302, e.Status);
        Assert.DoesNotContain("AllowAutoRedirect", e.Message);
    }

    [Fact]
    public async Task ARedirectOnAReadIsFollowed()
    {
        Server.Enqueue(Redirect(Server.Url + "/elsewhere")).Enqueue(Ok());

        await Get(RestClient());

        Assert.Equal("/elsewhere", Server.Requests[1].Path);
    }

    [Fact]
    public async Task AWriteRedirectedByTheCallersHttpClientHasAnUnknownOutcome()
    {
        Server.Enqueue(Redirect(Server.Url + "/elsewhere")).Enqueue(Ok());
        var client = Client(httpClient: new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = true }));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => client.Charts.MoveToArchiveAsync("chart1"));

        Assert.True(e.OutcomeIsUnknown);
        Assert.Equal(200, e.Status);
        Assert.Contains("AllowAutoRedirect", e.Message);
        Assert.Empty(Clock.Sleeps);
    }

    [Fact]
    public async Task AWriteThatGetsARedirectWithoutALocationHasAnUnknownOutcome()
    {
        Server.Enqueue(Json(302, "{}")).Always(Ok());

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(1, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
        Assert.Equal(302, e.Status);
    }

    public static IEnumerable<object[]> NeverSent() => new[]
    {
        new object[] { "a refused connection" },
        new object[] { "an unknown host" },
        new object[] { "a failed TLS handshake" },
        new object[] { "a connect timeout" }
    };

    private static Func<Exception> NeverSentFailure(string name) => name switch
    {
        "a refused connection" => () => new HttpRequestException(HttpRequestError.ConnectionError, "refused", new SocketException((int) SocketError.ConnectionRefused)),
        "an unknown host" => () => new HttpRequestException(HttpRequestError.NameResolutionError, "unknown host", new SocketException((int) SocketError.HostNotFound)),
        "a failed TLS handshake" => () => new HttpRequestException(HttpRequestError.SecureConnectionError, "handshake failed", new IOException("handshake")),
        "a connect timeout" => () => new TaskCanceledException("connect", new TimeoutException("connect timed out")),
        _ => throw new ArgumentException(name)
    };

    [Theory]
    [MemberData(nameof(NeverSent))]
    public async Task AWriteThatIsNeverSentIsRetriedTwiceAndHasAKnownOutcome(string name)
    {
        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(ClientThatThrows(NeverSentFailure(name))));

        Assert.Equal(2, Clock.Sleeps.Count);
        Assert.False(e.OutcomeIsUnknown);
        Assert.NotNull(e.IdempotencyKey);
    }

    [Theory]
    [MemberData(nameof(NeverSent))]
    public async Task AReadThatIsNeverSentIsRetriedTwice(string name)
    {
        await Assert.ThrowsAnyAsync<SeatsioException>(() => Get(ClientThatThrows(NeverSentFailure(name))));

        Assert.Equal(2, Clock.Sleeps.Count);
    }

    [Fact]
    public async Task AWriteToAClosedPortIsRetriedAndHasAKnownOutcome()
    {
        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient(url: UrlNobodyListensOn())));

        Assert.Equal(2, Clock.Sleeps.Count);
        Assert.False(e.OutcomeIsUnknown);
        Assert.Null(e.Status);
        Assert.IsType<HttpRequestException>(e.InnerException);
    }

    [Fact]
    public void TheSdksOwnHandlerGivesUpOnAConnectBeforeTheRequestTimesOut()
    {
        var connectTimeout = SeatsioRestClient.CreateHandler().ConnectTimeout;

        Assert.InRange(connectTimeout, TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(10) - TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task AFailureToConnectThroughAPlainRestClientHasNoStatus()
    {
        var response = await new RestClient(UrlNobodyListensOn()).ExecuteAsync(new RestRequest("/"));

        var e = Assert.ThrowsAny<SeatsioException>(() => RestUtil.AssertOkString(response));

        Assert.Null(e.Status);
    }

    [Theory]
    [InlineData("Get")]
    [InlineData("Post")]
    public async Task ARequestThatFailsWithAnExceptionThatIsNotANetworkFailureIsNotRetried(string method)
    {
        var client = ClientThatThrows(() => new InvalidOperationException("a bug in a handler"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Send(client, Enum.Parse<Method>(method), method == "Post" ? "{}" : null));

        Assert.Empty(Clock.Sleeps);
        Assert.IsType<InvalidOperationException>(e.InnerException);
    }

    [Theory]
    [InlineData("Get", typeof(ArgumentException))]
    [InlineData("Post", typeof(ArgumentException))]
    [InlineData("Get", typeof(NotSupportedException))]
    [InlineData("Post", typeof(NotSupportedException))]
    [InlineData("Get", typeof(UriFormatException))]
    [InlineData("Post", typeof(UriFormatException))]
    public async Task ARequestRejectedBeforeSendingIsNotRetriedEvenWhenItWrapsANetworkFailure(string method, Type rejection)
    {
        var client = ClientThatRejectsBeforeSending(rejection);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Send(client, Enum.Parse<Method>(method), method == "Post" ? "{}" : null));

        Assert.Empty(Clock.Sleeps);
        Assert.IsType(rejection, e.InnerException);
    }

    [Theory]
    [InlineData(typeof(ArgumentException))]
    [InlineData(typeof(NotSupportedException))]
    [InlineData(typeof(UriFormatException))]
    public async Task AWriteRejectedBeforeSendingHasAKnownOutcome(Type rejection)
    {
        var client = ClientThatRejectsBeforeSending(rejection);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(client));

        Assert.False(e.OutcomeIsUnknown);
        Assert.NotNull(e.IdempotencyKey);
    }

    public static IEnumerable<object[]> LostResponsesOtherThanTimeouts() => new[]
    {
        new object[] { "a connection reset" },
        new object[] { "a socket timeout" },
        new object[] { "a response that ended early" }
    };

    private static Func<Exception> LostResponseOtherThanATimeout(string name) => name switch
    {
        "a connection reset" => () => new HttpRequestException("reset", new IOException("reset", new SocketException((int) SocketError.ConnectionReset))),
        "a socket timeout" => () => new HttpRequestException("timed out", new IOException("timed out", new SocketException((int) SocketError.TimedOut))),
        "a response that ended early" => () => new HttpRequestException(HttpRequestError.ResponseEnded, "ended"),
        _ => throw new ArgumentException(name)
    };

    public static IEnumerable<object[]> ClientTimeouts() => new[]
    {
        new object[] { "the HttpClient's timeout" },
        new object[] { "the client's own timeout" }
    };

    private static Func<Exception> ClientTimeout(string name) => name switch
    {
        "the HttpClient's timeout" => () => new TaskCanceledException("request", new TimeoutException("request timed out", new TaskCanceledException())),
        "the client's own timeout" => () => new TaskCanceledException("request"),
        _ => throw new ArgumentException(name)
    };

    [Theory]
    [MemberData(nameof(LostResponsesOtherThanTimeouts))]
    public async Task AReadThatKeepsLosingItsResponseIsRetriedTwice(string name)
    {
        await Assert.ThrowsAnyAsync<SeatsioException>(() => Get(ClientThatThrows(LostResponseOtherThanATimeout(name))));

        Assert.Equal(2, Clock.Sleeps.Count);
    }

    [Theory]
    [MemberData(nameof(ClientTimeouts))]
    public async Task AReadThatTimesOutIsNotRetried(string name)
    {
        await Assert.ThrowsAnyAsync<SeatsioException>(() => Get(ClientThatThrows(ClientTimeout(name))));

        Assert.Empty(Clock.Sleeps);
    }

    [Theory]
    [MemberData(nameof(LostResponsesOtherThanTimeouts))]
    [MemberData(nameof(ClientTimeouts))]
    public async Task AWriteThatLosesItsResponseIsNotRetriedAndHasAnUnknownOutcome(string name)
    {
        var failure = ClientTimeouts().Any(row => (string) row[0] == name) ? ClientTimeout(name) : LostResponseOtherThanATimeout(name);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(ClientThatThrows(failure)));

        Assert.Empty(Clock.Sleeps);
        Assert.True(e.OutcomeIsUnknown);
        Assert.NotNull(e.IdempotencyKey);
        Assert.NotNull(e.InnerException);
    }

    public static IEnumerable<object[]> LostResponses() => FakeServer.LostResponses();

    [Theory]
    [MemberData(nameof(LostResponses))]
    public async Task AWriteWhoseResponseIsLostIsSentOnceAndHasAnUnknownOutcome(string lost)
    {
        Server.Enqueue(LostResponse(lost)).Always(Ok());

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        await Task.Delay(200);
        Assert.Equal(1, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
        Assert.NotNull(e.IdempotencyKey);
        Assert.NotNull(e.InnerException);
    }

    [Fact]
    public async Task AReadOnAReusedConnectionThatClosesWithoutAnAnswerIsResentByTheHttpLibrary()
    {
        Server.Enqueue(Ok()).Enqueue(ClosesGracefullyWithoutAnswer()).Always(Ok());
        var client = RestClient(0);
        await Get(client);

        await Get(client);

        Assert.Equal(3, Server.RequestCount);
        Assert.Empty(Clock.Sleeps);
    }

    [Fact]
    public async Task AReadWithATruncatedBodyIsRetriedAfterAWait()
    {
        Server.Enqueue(TruncatedBody()).Always(Ok());

        await Get(RestClient());

        Assert.Equal(2, Server.RequestCount);
        Assert.Single(Clock.Sleeps);
    }

    [Theory]
    [InlineData("Post")]
    [InlineData("Delete")]
    public async Task TheHttpLibraryDoesNotResendAWriteWithoutABodyOnAReusedConnection(string method)
    {
        Server.Enqueue(Ok()).Enqueue(ClosesGracefullyWithoutAnswer()).Always(Ok());
        var client = RestClient(0);
        await Send(client, Method.Get, null);

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Send(client, Enum.Parse<Method>(method), null));

        await Task.Delay(200);
        Assert.Equal(2, Server.RequestCount);
    }

    [Fact]
    public async Task AWriteWhoseResponseTimesOutIsNotRetriedAndHasAnUnknownOutcome()
    {
        Server.Enqueue(AnswersAfter(TimeSpan.FromSeconds(2))).Always(Ok());

        var e = await Assert.ThrowsAsync<SeatsioTimeoutException>(() => Post(RestClient(timeout: TimeSpan.FromMilliseconds(200))));

        Assert.Equal(1, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
        Assert.IsAssignableFrom<OperationCanceledException>(e.InnerException);
    }

    [Fact]
    public async Task AReadWhoseResponseTimesOutIsNotRetried()
    {
        Server.Enqueue(AnswersAfter(TimeSpan.FromSeconds(2))).Always(Ok());

        await Assert.ThrowsAsync<SeatsioTimeoutException>(() => Get(RestClient(timeout: TimeSpan.FromMilliseconds(200))));

        Assert.Equal(1, Server.RequestCount);
        Assert.Empty(Clock.Sleeps);
    }

    [Fact]
    public async Task RateLimitingBetweenServerErrorsDoesNotUseUpTheRetriesForServerErrors()
    {
        Server.Enqueue(ServerError()).Enqueue(RateLimited()).Enqueue(KeyInUse()).Enqueue(ServerError()).Always(ServerError());

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Get(RestClient()));

        Assert.Equal(5, Server.RequestCount);
    }

    [Fact]
    public async Task ServerErrorsBetweenRateLimitingCountTowardsMaxRetries()
    {
        Server.Enqueue(ServerError(), 2).Always(RateLimited());

        var e = await Assert.ThrowsAsync<RateLimitExceededException>(() => Get(RestClient()));

        Assert.Equal(6, Server.RequestCount);
        Assert.Equal("RATE_LIMIT_EXCEEDED", e.Errors[0].Code);
    }

    [Fact]
    public async Task AMaxRetriesBelowTwoAlsoLimitsTheRetriesForServerErrors()
    {
        Server.Always(ServerError());

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Get(RestClient(1)));

        Assert.Equal(2, Server.RequestCount);
    }

    [Fact]
    public async Task AMaxRetriesAboveFiveDoesNotRaiseTheRetriesForServerErrors()
    {
        Server.Always(ServerError());

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Get(RestClient(10)));

        Assert.Equal(3, Server.RequestCount);
    }

    [Fact]
    public async Task AServerErrorFollowedByARefusedConnectionKeepsTheOutcomeUnknown()
    {
        Server.Enqueue(ExecutedServerError());
        Clock.OnSleep = Server.Dispose;

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(2, Clock.Sleeps.Count);
        Assert.IsType<HttpRequestException>(e.InnerException);
        Assert.True(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task AServerErrorFollowedByRateLimitingKeepsTheOutcomeUnknown()
    {
        Server.Enqueue(ExecutedServerError()).Enqueue(RateLimited(), 5);

        var e = await Assert.ThrowsAsync<RateLimitExceededException>(() => Post(RestClient()));

        Assert.Equal(6, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task AServerErrorFollowedByARetryAfterOverThirtySecondsKeepsTheOutcomeUnknown()
    {
        Server.Enqueue(ExecutedServerError()).Enqueue(RateLimited(("Retry-After", "60")));

        var e = await Assert.ThrowsAsync<RateLimitExceededException>(() => Post(RestClient()));

        Assert.Equal(2, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
    }

    public static IEnumerable<object[]> ClientErrorsFromAServerThatCheckedTheKey() => new[]
    {
        new object[] { "executed" },
        new object[] { "reused" }
    };

    [Theory]
    [MemberData(nameof(ClientErrorsFromAServerThatCheckedTheKey))]
    public async Task AServerErrorFollowedByAClientErrorFromAServerThatCheckedTheKeyHasAKnownOutcome(string keyStatus)
    {
        var clientError = keyStatus == "reused" ? Errors(422, "IDEMPOTENCY_KEY_REUSED", KeyStatus("reused")) : Errors(400, "CHART_NOT_FOUND", KeyStatus("executed"));
        Server.Enqueue(ExecutedServerError()).Enqueue(clientError);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(2, Server.RequestCount);
        Assert.False(e.OutcomeIsUnknown);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(404)]
    public async Task AServerErrorFollowedByAClientErrorWithoutIdempotencyKeyStatusKeepsTheOutcomeUnknown(int status)
    {
        Server.Enqueue(ExecutedServerError()).Enqueue(Errors(status, "SOME_ERROR"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(2, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task AServerErrorFollowedByAClientErrorThatIgnoredTheKeyKeepsTheOutcomeUnknown()
    {
        Server.Enqueue(ExecutedServerError()).Enqueue(Errors(400, "CHART_NOT_FOUND", KeyStatus("ignored")));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(2, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task AClientErrorThatIgnoredTheKeyOnTheFirstAttemptHasAKnownOutcome()
    {
        Server.Enqueue(Errors(400, "CHART_NOT_FOUND", KeyStatus("ignored")));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.False(e.OutcomeIsUnknown);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(407)]
    public async Task AServerErrorFollowedByAnAnswerFromBeforeTheKeyCheckKeepsTheOutcomeUnknown(int status)
    {
        Server.Enqueue(ExecutedServerError()).Enqueue(Errors(status, "NOT_ALLOWED", KeyStatus("executed")));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(2, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(407)]
    public async Task AnAnswerFromBeforeTheKeyCheckOnTheFirstAttemptHasAKnownOutcome(int status)
    {
        Server.Enqueue(Errors(status, "NOT_ALLOWED"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.False(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task ARateLimitedWriteThatIgnoredTheKeyIsRetried()
    {
        Server.Enqueue(RateLimited(KeyStatus("ignored"))).Enqueue(Ok());

        await Post(RestClient());

        Assert.Equal(2, Server.RequestCount);
    }

    public static IEnumerable<object[]> AsksToComeBackLaterButIgnoredTheKey() => new[]
    {
        new object[] { "a 429" },
        new object[] { "a key in use" }
    };

    [Theory]
    [MemberData(nameof(AsksToComeBackLaterButIgnoredTheKey))]
    public async Task AWriteThatMayHaveRunIsNotRetriedOnceAResponseSaysTheKeyWasIgnored(string name)
    {
        var reply = name == "a 429" ? RateLimited(KeyStatus("ignored")) : KeyInUse(KeyStatus(" Ignored "));
        Server.Enqueue(ExecutedServerError()).Enqueue(reply).Always(Ok());

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(2, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task NoRetryStartsMoreThanFiveMinutesAfterTheCallStarted()
    {
        Server.DispatchInsteadOfQueue = (_, count) =>
        {
            Clock.Advance(count == 1 ? FiveMinutes - TimeSpan.FromSeconds(1) : TimeSpan.Zero);
            return Task.FromResult(ExecutedServerError());
        };

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.True(Clock.MonotonicElapsed <= FiveMinutes);
        Assert.InRange(Server.RequestCount, 2, 5);
        Assert.Equal(500, e.Status);
        Assert.True(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task ARetryWhoseWaitOverranTheFiveMinuteDeadlineIsNotSent()
    {
        Server.Always(ExecutedServerError());
        Clock.BeforeSleep = () => Clock.Advance(FiveMinutes);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(1, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task ACallThatTookMoreThanFiveMinutesIsNotRetried()
    {
        Server.DispatchInsteadOfQueue = (_, _) =>
        {
            Clock.Advance(FiveMinutes);
            return Task.FromResult(ExecutedServerError());
        };

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient()));

        Assert.Equal(1, Server.RequestCount);
        Assert.Empty(Clock.Sleeps);
    }

    [Fact]
    public void MaxRetriesCannotBeNegative()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Client().SetMaxRetries(-1));
    }

    public static IEnumerable<object[]> RetryableReplies() => new[]
    {
        new object[] { "server error" },
        new object[] { "key in use" },
        new object[] { "rate limited" }
    };

    [Theory]
    [MemberData(nameof(RetryableReplies))]
    public async Task MaxRetriesZeroTurnsOffEveryRetry(string name)
    {
        var reply = name switch
        {
            "server error" => ExecutedServerError(),
            "key in use" => KeyInUse(),
            _ => RateLimited()
        };
        Server.Enqueue(reply).Enqueue(Ok());

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient(0)));

        Assert.Equal(1, Server.RequestCount);
        Assert.Empty(Clock.Sleeps);
    }

    [Fact]
    public async Task MaxRetriesZeroAlsoTurnsOffRetryingAWriteThatIsNeverSent()
    {
        await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient(0, UrlNobodyListensOn())));

        Assert.Empty(Clock.Sleeps);
    }

    [Fact]
    public async Task MaxRetriesZeroAlsoTurnsOffRetryingALostResponseOnARead()
    {
        Server.Enqueue(TruncatedBody()).Always(Ok());

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Get(RestClient(0)));

        Assert.Equal(1, Server.RequestCount);
    }

    [Fact]
    public async Task SetMaxRetriesZeroOnTheClientTurnsOffRetries()
    {
        Server.Enqueue(ExecutedServerError()).Enqueue(Ok());

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Client().SetMaxRetries(0).Charts.MoveToArchiveAsync("chart1"));

        Assert.Equal(1, Server.RequestCount);
    }

    [Fact]
    public async Task CancellingDuringTheWaitStopsRetryingAndThrowsTheLastFailure()
    {
        using var cancellation = new CancellationTokenSource();
        Server.Always(ExecutedServerError());
        Clock.BeforeSleep = cancellation.Cancel;

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Client().Charts.MoveToArchiveAsync("chart1", cancellation.Token));

        Assert.Equal(1, Server.RequestCount);
        Assert.Empty(Clock.Sleeps);
        Assert.Equal("INTERNAL_ERROR", e.Errors[0].Code);
        Assert.True(e.OutcomeIsUnknown);
        Assert.True(cancellation.IsCancellationRequested);
    }

    [Theory]
    [InlineData("Get")]
    [InlineData("Post")]
    public async Task ARequestThatTheCallerCancelsIsNotRetried(string method)
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        Server.Enqueue(AnswersAfter(TimeSpan.FromSeconds(2))).Always(Ok());

        var response = await RestClient().ExecuteAsync(new RestRequest("/", Enum.Parse<Method>(method)), cancellation.Token);
        var e = Assert.ThrowsAny<SeatsioException>(() => RestUtil.AssertOkString(response));

        Assert.Equal(1, Server.RequestCount);
        Assert.Empty(Clock.Sleeps);
        Assert.Equal(method == "Post", e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task TheCallersInterceptorsRunOncePerAttempt()
    {
        Server.Enqueue(ExecutedServerError()).Enqueue(Ok());
        var counter = new CountingInterceptor();
        var request = new RestRequest("/", Method.Post) { Interceptors = new() { counter } };
        var client = new SeatsioRestClient(new RestClientOptions(Server.Url) { Interceptors = new() { counter } },
            SeatsioRestClient.CreateHttpClient(), 1, Clock);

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
    public async Task ADownloadIsRetried()
    {
        Server.Enqueue(ServerError()).Enqueue(Json(200, "a,b"));

        var stream = await RestClient().DownloadStreamAsync(new RestRequest("/"));

        Assert.Equal("a,b", await new StreamReader(stream).ReadToEndAsync());
        Assert.Equal(2, Server.RequestCount);
    }

    [Fact]
    public async Task AFailedDownloadReturnsNull()
    {
        Server.Enqueue(ServerError());

        var stream = await RestClient(0).DownloadStreamAsync(new RestRequest("/"));

        Assert.Null(stream);
    }

    [Fact]
    public async Task AFailedDownloadThrowsWithThrowOnAnyError()
    {
        Server.Enqueue(ServerError(), 2);
        var client = new SeatsioRestClient(new RestClientOptions(Server.Url) { ThrowOnAnyError = true }, SeatsioRestClient.CreateHttpClient(), 1, Clock);

        await Assert.ThrowsAnyAsync<SeatsioException>(() => client.DownloadStreamAsync(new RestRequest("/")));

        Assert.Equal(2, Server.RequestCount);
    }

    [Fact]
    public async Task ACsvReportGoesThroughTheRetryLoop()
    {
        Server.Enqueue(ServerError()).Enqueue(Json(200, "a,b"));

        var csv = await Client().EventReports.FlatListCsvAsync("event1");

        Assert.Equal("a,b", csv);
        Assert.Equal(2, Server.RequestCount);
    }

    [Fact]
    public async Task ARequestThatIsSentAgainAfterAFailureDoesNotKeepTheOldFailure()
    {
        Server.Enqueue(Errors(400, "CHART_NOT_FOUND")).Always(Ok());
        var client = RestClient();
        var request = new RestRequest("/", Method.Post);

        var failed = await client.ExecuteAsync(request);
        Assert.ThrowsAny<SeatsioException>(() => RestUtil.AssertOkString(failed));

        var succeeded = await client.ExecuteAsync(request);

        RestUtil.AssertOkString(succeeded);
    }

    [Fact]
    public async Task ThrowOnAnyErrorThrowsTheFailureAfterTheRetries()
    {
        Server.Enqueue(ExecutedServerError(), 2);
        var client = new SeatsioRestClient(new RestClientOptions(Server.Url) { ThrowOnAnyError = true }, SeatsioRestClient.CreateHttpClient(), 1, Clock);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => client.ExecuteAsync(new RestRequest("/", Method.Post)));

        Assert.Equal(2, Server.RequestCount);
        Assert.True(e.OutcomeIsUnknown);
    }

    private SeatsioRestClient ClientThatRejectsBeforeSending(Type rejection)
    {
        return ClientThatThrows(() => (Exception) Activator.CreateInstance(rejection, "rejected", new IOException("wrapped")));
    }

    private void AssertOneKeyForAllAttempts(int attempts)
    {
        var keys = Server.Requests.Select(r => r.IdempotencyKey).ToList();
        Assert.Equal(attempts, keys.Count);
        Assert.NotNull(keys[0]);
        Assert.Single(keys.Distinct());
    }
}
