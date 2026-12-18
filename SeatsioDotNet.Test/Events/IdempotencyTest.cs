using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using SeatsioDotNet.Test.Retries;
using Xunit;

namespace SeatsioDotNet.Test.Events;

public class IdempotencyTest() : IdempotencyTestBase(true)
{
    [Fact]
    public async Task TheSameKeyReplaysTheResponse()
    {
        var chartKey = CreateTestChart();
        var key = Guid.NewGuid().ToString();

        var first = await CreateEvent("{\"chartKey\": \"" + chartKey + "\"}", key);
        var second = await CreateEvent("{\"chartKey\": \"" + chartKey + "\"}", key);

        Assert.Equal(IdOf(first.Body), IdOf(second.Body));
        Assert.Equal("executed", first.KeyStatus);
        Assert.Equal("replayed", second.KeyStatus);
    }

    [Fact]
    public async Task TheSameKeyWithADifferentRequestIsRejected()
    {
        var chartKey = CreateTestChart();
        var key = Guid.NewGuid().ToString();
        await CreateEvent("{\"chartKey\": \"" + chartKey + "\"}", key);

        var second = await CreateEvent("{\"chartKey\": \"" + chartKey + "\", \"eventKey\": \"anotherEvent\"}", key);

        Assert.Contains("IDEMPOTENCY_KEY_REUSED", second.Body);
    }

    [Fact]
    public async Task AFailedWriteExposesItsKey()
    {
        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Client.Events.CreateAsync("unknownChart"));

        Assert.Equal("CHART_NOT_FOUND", e.Errors[0].Code);
        Assert.NotNull(e.IdempotencyKey);
        Assert.False(e.OutcomeIsUnknown);
    }
}

public class IdempotencyOffTest() : IdempotencyTestBase(false)
{
    [Fact]
    public async Task TheKeyIsIgnored()
    {
        var chartKey = CreateTestChart();
        var key = Guid.NewGuid().ToString();

        var first = await CreateEvent("{\"chartKey\": \"" + chartKey + "\"}", key);
        var second = await CreateEvent("{\"chartKey\": \"" + chartKey + "\"}", key);

        Assert.NotEqual(IdOf(first.Body), IdOf(second.Body));
        Assert.Equal("ignored", first.KeyStatus);
    }
}

public abstract class IdempotencyTestBase : SeatsioClientTest
{
    private readonly bool _idempotencyEnabled;

    protected IdempotencyTestBase(bool idempotencyEnabled) : base(idempotencyEnabled ? new { idempotencyEnabled = true } : null)
    {
        _idempotencyEnabled = idempotencyEnabled;
    }

    [Fact]
    public async Task ALostResponseIsNotRetriedAndHasAnUnknownOutcome()
    {
        var chartKey = CreateTestChart();
        using var proxy = ForwardingButDroppingTheResponseOfRequest(1);
        var clientViaProxy = new SeatsioClient(User.SecretKey, null, proxy.Url);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => clientViaProxy.Events.CreateAsync(chartKey));

        Assert.True(e.OutcomeIsUnknown, "idempotency enabled: " + _idempotencyEnabled);
        Assert.Equal(1, proxy.RequestCount);
        Assert.Single(await Client.Events.ListAllAsync().ToListAsync());
    }

    protected record Response(string Body, string KeyStatus);

    protected async Task<Response> CreateEvent(string body, string key)
    {
        using var httpClient = new HttpClient();
        var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl + "/events")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(User.SecretKey + ":")));
        request.Headers.Add("Idempotency-Key", key);
        var response = await httpClient.SendAsync(request);
        var keyStatus = response.Headers.TryGetValues("Idempotency-Key-Status", out var values) ? values.Single() : null;
        return new Response(await response.Content.ReadAsStringAsync(), keyStatus);
    }

    protected static long IdOf(string body) => JsonDocument.Parse(body).RootElement.GetProperty("id").GetInt64();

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
