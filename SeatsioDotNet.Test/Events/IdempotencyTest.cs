using System;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using SeatsioDotNet.Events;
using SeatsioDotNet.Test.Retries;
using Xunit;

namespace SeatsioDotNet.Test.Events;

public class IdempotencyTest : SeatsioClientTest
{
    public IdempotencyTest() : base(new { idempotencyEnabled = true })
    {
    }

    [Fact]
    public async Task TheSameKeyReplaysTheResponse()
    {
        var chartKey = CreateTestChart();
        var clientWithKey = Client.WithIdempotencyKey(Guid.NewGuid());

        var first = await clientWithKey.Events.CreateAsync(chartKey);
        var second = await clientWithKey.Events.CreateAsync(chartKey);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.Key, second.Key);
    }

    [Fact]
    public async Task TheSameKeyWithADifferentRequestIsRejected()
    {
        var chartKey = CreateTestChart();
        var clientWithKey = Client.WithIdempotencyKey(Guid.NewGuid());
        await clientWithKey.Events.CreateAsync(chartKey);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() =>
            clientWithKey.Events.CreateAsync(chartKey, new CreateEventParams().WithKey("anotherEvent")));

        Assert.Equal("IDEMPOTENCY_KEY_REUSED", e.Errors[0].Code);
        Assert.False(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task AFailedWriteExposesTheSuppliedKey()
    {
        var key = Guid.NewGuid();

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Client.WithIdempotencyKey(key).Events.CreateAsync("unknownChart"));

        Assert.Equal(key, e.IdempotencyKey);
        Assert.False(e.OutcomeIsUnknown);
    }

    [Fact]
    public async Task ALostResponseIsRetriedAutomaticallyAndCreatesOneEvent()
    {
        var chartKey = CreateTestChart();
        using var proxy = ForwardingButDroppingTheResponseOfRequest(2);
        var clientViaProxy = new SeatsioClient(User.SecretKey, null, proxy.Url);

        var first = await clientViaProxy.Events.CreateAsync(chartKey);
        var second = await clientViaProxy.Events.CreateAsync(chartKey);

        Assert.Equal(3, proxy.RequestCount);
        var events = await Client.Events.ListAllAsync().ToListAsync();
        Assert.Equal(new[] { first.Id, second.Id }.OrderBy(id => id), events.Select(e => e.Id).OrderBy(id => id));
    }

    [Fact]
    public async Task RetryingALostResponseByHandWithTheSameKeyCreatesOneEvent()
    {
        var chartKey = CreateTestChart();
        using var proxy = ForwardingButDroppingTheResponseOfRequest(2);
        var clientViaProxy = new SeatsioClient(User.SecretKey, null, proxy.Url).SetMaxRetries(0);

        var first = await clientViaProxy.Events.CreateAsync(chartKey);
        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => clientViaProxy.Events.CreateAsync(chartKey));
        Assert.True(e.OutcomeIsUnknown);
        var retried = await Client.WithIdempotencyKey(e.IdempotencyKey!.Value).Events.CreateAsync(chartKey);

        Assert.Equal(2, proxy.RequestCount);
        var events = await Client.Events.ListAllAsync().ToListAsync();
        Assert.Equal(new[] { first.Id, retried.Id }.OrderBy(id => id), events.Select(ev => ev.Id).OrderBy(id => id));
    }

    private static FakeServer ForwardingButDroppingTheResponseOfRequest(int requestToDrop)
    {
        var httpClient = new HttpClient();
        return new FakeServer
        {
            DispatchInsteadOfQueue = async (request, count) =>
            {
                var forwarded = new HttpRequestMessage(new HttpMethod(request.Method), BaseUrl + request.Path);
                if (request.Body.Length > 0 || request.Method != "GET")
                {
                    forwarded.Content = new StringContent(request.Body, Encoding.UTF8, "application/json");
                }

                foreach (var (name, values) in request.Headers)
                {
                    if (!name.Equals("Host", StringComparison.OrdinalIgnoreCase) &&
                        !name.StartsWith("Content-", StringComparison.OrdinalIgnoreCase))
                    {
                        forwarded.Headers.TryAddWithoutValidation(name, values);
                    }
                }

                var response = await httpClient.SendAsync(forwarded);
                var body = await response.Content.ReadAsStringAsync();
                return count == requestToDrop ? FakeServer.ClosesWithoutAnswer() : FakeServer.Json((int) response.StatusCode, body);
            }
        };
    }
}
