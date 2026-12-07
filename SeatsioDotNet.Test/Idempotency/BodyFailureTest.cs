using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RestSharp;
using Xunit;

namespace SeatsioDotNet.Test.Idempotency;

public class BodyFailureTest : IdempotencyTestBase
{
    [Fact]
    public async Task AWriteIsNotRetriedWhenTheBodyFailsAfterAnIgnoredStatus()
    {
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("executed"));
        await Write();
        Handler.Then(_ => FakeHandler.BodyFails(HttpStatusCode.OK, "ignored")).Then(HttpStatusCode.OK);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(2, Handler.Count);
        Assert.Equal(1, Client.SharedIdempotencyState.IgnoredCount);
        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task AWriteIsStillRetriedWhenTheBodyFailsAfterAHonoredStatus()
    {
        Handler.Then(_ => FakeHandler.BodyFails(HttpStatusCode.OK, "executed"))
            .Then(HttpStatusCode.OK, "{}", FakeHandler.Status("replayed"));

        await Write();

        Assert.Equal(2, Handler.Count);
        Assert.Equal(Handler.Requests[0].IdempotencyKey, Handler.Requests[1].IdempotencyKey);
    }

    [Fact]
    public async Task ABodyThatFailsOnARouteWithoutATrustedStatusLeavesTheOutcomeUnknown()
    {
        Handler.Then(_ => FakeHandler.BodyFails(HttpStatusCode.OK)).Then(HttpStatusCode.OK);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(1, Handler.Count);
        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
        Assert.Null(e.IdempotencyKeyHonored);
        Assert.IsNotType<SeatsioTimeoutException>(e);
    }

    [Fact]
    public async Task ABodyThatFailsOnAGetIsNotReturnedAsAnEmptyAnswer()
    {
        Handler.Then(_ => FakeHandler.BodyFails(HttpStatusCode.OK)).Then(HttpStatusCode.OK);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Read());

        Assert.Equal(1, Handler.Count);
        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task ABodyThatHangsTimesOutWithinTheRequestTimeout()
    {
        var handler = new FakeHandler().Then(_ => new HttpResponseMessageWithHangingBody());
        var client = new SeatsioRestClient(new RestClientOptions(BaseUrl) { Timeout = TimeSpan.FromMilliseconds(200) }, 0,
            new System.Net.Http.HttpClient(handler));

        var response = await client.ExecuteAsync(new RestRequest("/charts", Method.Post)).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(SeatsioRestClient.TryGetFailure(response, out var e));
        Assert.IsType<SeatsioTimeoutException>(e);
        Assert.True(e.OutcomeIsUnknown);
    }

    private sealed class HttpResponseMessageWithHangingBody : System.Net.Http.HttpResponseMessage
    {
        public HttpResponseMessageWithHangingBody() : base(HttpStatusCode.OK)
        {
            Content = new HangingContent();
        }
    }

    private sealed class HangingContent : System.Net.Http.HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext context, CancellationToken cancellationToken) =>
            await Task.Delay(Timeout.Infinite, cancellationToken);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}

public class RealSocketBodyFailureTest
{
    [Fact]
    public async Task ATruncatedBodyOnTheDefaultHttpStackRecordsTheStatusAndIsNotRetried()
    {
        var clock = new FakeClock();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var connections = 0;
        var serving = Task.Run(async () =>
        {
            while (true)
            {
                using var socket = await listener.AcceptSocketAsync();
                Interlocked.Increment(ref connections);
                await using var stream = new NetworkStream(socket);
                await ReadRequest(stream);
                var answer = "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nIdempotency-Key-Status: ignored\r\n" +
                             "Content-Length: 100\r\nConnection: close\r\n\r\n{\"truncated\":";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(answer));
                await stream.FlushAsync();
                socket.Shutdown(SocketShutdown.Both);
            }
        });
        var port = ((IPEndPoint) listener.LocalEndpoint).Port;
        var client = new SeatsioClient("secret", null, "http://127.0.0.1:" + port, null, clock);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => client.Charts.CreateAsync());

        Assert.Equal(1, connections);
        Assert.Equal(1, client.SharedIdempotencyState.IgnoredCount);
        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    private static async Task ReadRequest(Stream stream)
    {
        var buffer = new byte[8192];
        var received = new StringBuilder();
        while (true)
        {
            var read = await stream.ReadAsync(buffer);
            if (read == 0)
            {
                return;
            }

            received.Append(Encoding.ASCII.GetString(buffer, 0, read));
            var text = received.ToString();
            var end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (end < 0)
            {
                continue;
            }

            var lengthLine = Array.Find(text[..end].Split("\r\n"), l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
            var length = lengthLine == null ? 0 : int.Parse(lengthLine["Content-Length:".Length..].Trim());
            if (Encoding.ASCII.GetByteCount(text) - end - 4 >= length)
            {
                return;
            }
        }
    }
}
