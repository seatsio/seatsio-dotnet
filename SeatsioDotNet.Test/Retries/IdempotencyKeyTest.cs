using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RestSharp;
using Xunit;

namespace SeatsioDotNet.Test.Retries;

public class IdempotencyKeyTest : RetryTestBase
{
    [Theory]
    [InlineData("Post")]
    [InlineData("Delete")]
    [InlineData("Put")]
    [InlineData("Patch")]
    public async Task AWriteSendsAV4UuidKey(string method)
    {
        Server.Enqueue(FakeServer.Ok());

        await Send(RestClient(), Enum.Parse<Method>(method), method == "Delete" ? null : "{}");

        Assert.True(IsV4Uuid(Server.Requests.Single().IdempotencyKey));
    }

    [Fact]
    public async Task AReadSendsNoKey()
    {
        Server.Enqueue(FakeServer.Ok());

        await Get(RestClient());

        Assert.Empty(Server.Requests.Single().HeaderValues("Idempotency-Key"));
    }

    [Fact]
    public async Task TwoCallsGetDifferentKeys()
    {
        Server.Enqueue(FakeServer.Ok(), 2);
        var client = RestClient();

        await Post(client);
        await Post(client);

        Assert.NotEqual(Server.Requests[0].IdempotencyKey, Server.Requests[1].IdempotencyKey);
    }

    [Fact]
    public async Task EveryAttemptOfACallSendsTheSameKey()
    {
        Server.Enqueue(FakeServer.ServerError(), 2).Enqueue(FakeServer.Ok());

        await Post(RestClient());

        Assert.Equal(3, Server.RequestCount);
        Assert.Single(Server.Requests.Select(r => r.IdempotencyKey).Distinct());
        Assert.NotNull(Server.Requests[0].IdempotencyKey);
    }

    [Fact]
    public async Task AClientWithAnIdempotencyKeySendsItOnEveryWrite()
    {
        Server.Enqueue(FakeServer.Ok(), 3);
        var key = Guid.NewGuid();
        var client = Client().WithIdempotencyKey(key);

        await client.Charts.MoveToArchiveAsync("chart1");
        await client.Events.DeleteAsync("event1");
        await client.Events.RetrieveAsync("event1");

        Assert.Equal(new[] { key.ToString(), key.ToString(), null }, Server.Requests.Select(r => r.IdempotencyKey));
    }

    [Fact]
    public async Task AClientWithAnIdempotencyKeyKeepsTheOtherHeaders()
    {
        Server.Enqueue(FakeServer.Ok());
        var client = new SeatsioClient("secretKey", "aWorkspaceKey", Server.Url, null, Clock).WithIdempotencyKey(Guid.NewGuid());

        await client.Charts.MoveToArchiveAsync("chart1");

        var request = Server.Requests.Single();
        Assert.Equal("aWorkspaceKey", request.Header("X-Workspace-Key"));
        Assert.Equal(".NET", request.Header("X-Client-Lib"));
        Assert.StartsWith("Basic ", request.Header("Authorization"));
    }

    [Fact]
    public async Task HeadersAreSentOncePerAttempt()
    {
        Server.Enqueue(FakeServer.ServerError()).Enqueue(FakeServer.Ok());

        await Client().Charts.MoveToArchiveAsync("chart1");

        Assert.All(Server.Requests, r =>
        {
            Assert.Single(r.HeaderValues("X-Client-Lib"));
            Assert.Single(r.HeaderValues("Idempotency-Key"));
            Assert.Single(r.HeaderValues("Authorization"));
        });
    }

    public static IEnumerable<object[]> NotV4Uuids() => new[]
    {
        new object[] { "f81d4fae-7dec-11d0-a765-00a0c91e6bf6" },
        new object[] { "00000000-0000-0000-0000-000000000000" },
        new object[] { "550e8400-e29b-41d4-c716-446655440000" }
    };

    [Theory]
    [MemberData(nameof(NotV4Uuids))]
    public void TheKeyMustBeAV4Uuid(string key)
    {
        Assert.Throws<ArgumentException>(() => Client().WithIdempotencyKey(Guid.Parse(key)));
    }

    public static IEnumerable<object[]> ErrorResponses() => new[]
    {
        new object[] { FakeServer.Errors(400, "EVENT_NOT_FOUND") },
        new object[] { FakeServer.Json(500, "{}") },
        new object[] { FakeServer.Json(500, "{\"errors\": []}") },
        new object[] { FakeServer.Json(500, "{\"errors\": null}") },
        new object[] { FakeServer.Json(500, "{\"errors\": [null]}") },
        new object[] { FakeServer.Json(400, "{\"errors\": [null, {\"code\": \"EVENT_NOT_FOUND\", \"message\": \"not found\"}]}") },
        new object[] { FakeServer.Json(500, "null") },
        new object[] { FakeServer.Json(500, "malformed") }
    };

    [Theory]
    [MemberData(nameof(ErrorResponses))]
    public async Task AFailedWriteExposesItsKey(FakeServer.Reply reply)
    {
        Server.Enqueue(reply);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient(0)));

        Assert.Equal(Server.Requests.Single().IdempotencyKey, e.IdempotencyKey.ToString());
    }

    [Theory]
    [MemberData(nameof(ErrorResponses))]
    public async Task AFailedReadHasNoKey(FakeServer.Reply reply)
    {
        Server.Enqueue(reply);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Get(RestClient(0)));

        Assert.Null(e.IdempotencyKey);
        Assert.False(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task AWriteThatFailedToConnectExposesItsKey()
    {
        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Post(RestClient(0, FakeServer.UrlNobodyListensOn())));

        Assert.True(IsV4Uuid(e.IdempotencyKey.ToString()));
    }

    [Fact]
    public async Task AnErrorWithoutAnErrorCodeKeepsTheStatusAndBodyInTheMessage()
    {
        Server.Enqueue(FakeServer.Json(400, "{\"errors\": [], \"requestId\": \"aRequestId\"}"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Get(RestClient(0)));

        Assert.Contains("400", e.Message);
        Assert.Contains("\"errors\": []", e.Message);
        Assert.Equal("aRequestId", e.RequestId);
    }

    private static bool IsV4Uuid(string key)
    {
        return key != null && Guid.TryParse(key, out _) && key[14] == '4' && "89ab".Contains(key[19]);
    }
}
