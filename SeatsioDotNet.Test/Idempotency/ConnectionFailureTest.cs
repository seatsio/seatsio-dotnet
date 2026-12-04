using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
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

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Read());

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

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(6, Handler.Count);
        Assert.False(e.OutcomeIsUnknown);
        Assert.True(e.IsSafeToRetryWithSameKey);
        Assert.Null(e.IdempotencyKeyHonored);
        Assert.Null(e.IdempotencyKeyWindow);
    }

    [Fact]
    public async Task NeverSentRetriesDoNotStartThirtySecondsAfterTheFirstAttempt()
    {
        var attemptStarts = new List<TimeSpan>();
        Handler.Always(_ =>
        {
            attemptStarts.Add(Clock.Elapsed);
            Clock.Advance(TimeSpan.FromSeconds(12));
            throw FakeHandler.ConnectionRefused();
        });

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Read());

        Assert.Equal(3, attemptStarts.Count);
        Assert.All(attemptStarts, start => Assert.True(start - attemptStarts[0] < TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task ANeverSentRetryIsNotSentWhenTheBackoffEndsLateAfterThirtySeconds()
    {
        Handler.Then(_ =>
        {
            Clock.Advance(TimeSpan.FromSeconds(29));
            throw FakeHandler.ConnectionRefused();
        }).Then(HttpStatusCode.OK);
        Clock.BeforeSleep = _ =>
        {
            Clock.Advance(TimeSpan.FromSeconds(5));
            return Task.CompletedTask;
        };

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Read());

        Assert.Equal(1, Handler.Count);
    }

    [Fact]
    public async Task WritesThatMayHaveRunAreNotRetriedOnAnUnknownRoute()
    {
        Handler.ThenThrow(FakeHandler.ConnectionReset);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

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

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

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

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(3, Handler.Count);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task RequestsRejectedBeforeSendingAreNotRetriedAndWereNotExecuted()
    {
        Handler.Always(_ => throw new NotSupportedException("unsupported scheme"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(1, Handler.Count);
        Assert.False(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task ARequestTimeoutOfAWriteIsATimeoutWithAnUnknownOutcome()
    {
        Handler.ThenThrow(() => new TaskCanceledException("timeout", new TimeoutException("canceled", new TaskCanceledException())));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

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

    [Fact]
    public async Task AConnectTimeoutOnTheDefaultHttpStackCountsAsNeverSent()
    {
        var clock = new FakeClock();
        var connects = 0;
        var httpClient = SeatsioRestClient.CreateHttpClient(TimeSpan.FromMilliseconds(50), async (_, cancellationToken) =>
        {
            Interlocked.Increment(ref connects);
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return Stream.Null;
        });
        var client = new SeatsioClient("secret", null, "http://api.seatsio.test", httpClient, clock).SetMaxRetries(1);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => client.Charts.CreateAsync());

        Assert.Equal(2, connects);
        Assert.IsNotType<SeatsioTimeoutException>(e);
        Assert.False(e.OutcomeIsUnknown);
        Assert.True(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task AHangingTlsHandshakeOnTheDefaultHttpStackCountsAsNeverSent()
    {
        var clock = new FakeClock();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var accepted = new List<Socket>();
        var accepting = Task.Run(async () =>
        {
            while (true)
            {
                var socket = await listener.AcceptSocketAsync();
                lock (accepted) accepted.Add(socket);
            }
        });
        var port = ((IPEndPoint) listener.LocalEndpoint).Port;
        var httpClient = SeatsioRestClient.CreateHttpClient(TimeSpan.FromMilliseconds(200));
        var client = new SeatsioClient("secret", null, "https://127.0.0.1:" + port, httpClient, clock).SetMaxRetries(1);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => client.Charts.CreateAsync());

        lock (accepted)
        {
            Assert.Equal(2, accepted.Count);
            accepted.ForEach(s => s.Dispose());
        }
        Assert.IsNotType<SeatsioTimeoutException>(e);
        Assert.False(e.OutcomeIsUnknown);
        Assert.True(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task AHandlerConnectTimeoutOnACustomHttpClientCountsAsNeverSent()
    {
        var clock = new FakeClock();
        var connects = 0;
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromMilliseconds(50),
            ConnectCallback = async (_, cancellationToken) =>
            {
                Interlocked.Increment(ref connects);
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return Stream.Null;
            }
        };
        var client = new SeatsioClient("secret", null, "http://api.seatsio.test", new HttpClient(handler), clock)
            .SetMaxRetries(1);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => client.Charts.CreateAsync());

        Assert.Equal(2, connects);
        Assert.IsNotType<SeatsioTimeoutException>(e);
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

    public static TheoryData<Exception> RejectionsBeforeSending => new()
    {
        new NotSupportedException("scheme"),
        new UriFormatException("uri"),
        new ArgumentException("argument")
    };

    [Theory]
    [MemberData(nameof(RejectionsBeforeSending))]
    public void RequestsRejectedBeforeSendingWereNeverSent(Exception rejection)
    {
        Assert.True(SeatsioRestClient.NeverSent(rejection));
        Assert.True(SeatsioRestClient.RejectedBeforeSending(rejection));
    }

    [Theory]
    [MemberData(nameof(RejectionsBeforeSending))]
    public void WrappedRejectionsMayHaveBeenSent(Exception rejection)
    {
        Assert.False(SeatsioRestClient.NeverSent(new InvalidOperationException("wrapped", rejection)));
        Assert.False(SeatsioRestClient.NeverSent(new HttpRequestException("wrapped", rejection)));
    }

    [Fact]
    public void UnknownFailuresAndTimeoutsMayHaveBeenSent()
    {
        Assert.False(SeatsioRestClient.NeverSent(new InvalidOperationException()));
        Assert.False(SeatsioRestClient.NeverSent(new TaskCanceledException()));
        Assert.False(SeatsioRestClient.NeverSent(new System.IO.IOException()));
        Assert.False(SeatsioRestClient.NeverSent(null));
    }

    [Fact]
    public void AHandlerConnectTimeoutWasNeverSent()
    {
        var connectTimeout = new TaskCanceledException("canceled", new TimeoutException("connect timeout"));

        Assert.True(SeatsioRestClient.NeverSent(connectTimeout));
    }

    [Fact]
    public void AnHttpClientRequestTimeoutMayHaveBeenSent()
    {
        var requestTimeout = new TaskCanceledException("timeout",
            new TimeoutException("canceled", new TaskCanceledException()));

        Assert.False(SeatsioRestClient.NeverSent(requestTimeout));
    }
}
