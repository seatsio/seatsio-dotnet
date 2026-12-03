using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SeatsioDotNet.Events;
using Xunit;

namespace SeatsioDotNet.Test.Events;

public class IdempotencyTest : SeatsioClientTest
{
    [Fact]
    public async Task TheSameKeyReplaysTheResponse()
    {
        var client = CreateSeatsioClient(CreateTestCompanyWithIdempotencyEnabled().SecretKey);
        var chart = await client.Charts.CreateAsync();
        var clientWithKey = client.WithIdempotencyKey(Guid.NewGuid());

        var first = await clientWithKey.Events.CreateAsync(chart.Key);
        var second = await clientWithKey.Events.CreateAsync(chart.Key);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.Key, second.Key);
    }

    [Fact]
    public async Task TheSameKeyWithADifferentRequestIsRejected()
    {
        var client = CreateSeatsioClient(CreateTestCompanyWithIdempotencyEnabled().SecretKey);
        var chart = await client.Charts.CreateAsync();
        var clientWithKey = client.WithIdempotencyKey(Guid.NewGuid());
        await clientWithKey.Events.CreateAsync(chart.Key);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() =>
            clientWithKey.Events.CreateAsync(chart.Key, new CreateEventParams().WithKey("anotherEvent")));

        Assert.Equal("IDEMPOTENCY_KEY_REUSED", e.Errors[0].Code);
        Assert.True(e.IdempotencyKeyHonored);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task TheKeyIsIgnoredWhenIdempotencyIsNotEnabledForTheCompany()
    {
        var chart = await Client.Charts.CreateAsync();
        var clientWithKey = Client.WithIdempotencyKey(Guid.NewGuid());

        var first = await clientWithKey.Events.CreateAsync(chart.Key);
        var second = await clientWithKey.Events.CreateAsync(chart.Key);

        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public async Task TheSuppliedKeyIsAvailableOnAFailedRequest()
    {
        var client = CreateSeatsioClient(CreateTestCompanyWithIdempotencyEnabled().SecretKey);
        var key = Guid.NewGuid();

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() =>
            client.WithIdempotencyKey(key).Events.CreateAsync("unknownChart"));

        Assert.Equal(key, e.IdempotencyKey);
    }

    [Fact]
    public async Task TheGeneratedKeyIsAvailableOnAFailedRequest()
    {
        var client = CreateSeatsioClient(CreateTestCompanyWithIdempotencyEnabled().SecretKey);

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => client.Events.CreateAsync("unknownChart"));

        Assert.NotNull(e.IdempotencyKey);
        Assert.Equal('4', e.IdempotencyKey.Value.ToString("D")[14]);
    }

    [Fact]
    public async Task ARetryAfterALostResponseCreatesOneEvent()
    {
        var secretKey = CreateTestCompanyWithIdempotencyEnabled().SecretKey;
        var client = CreateSeatsioClient(secretKey);
        var chart = await client.Charts.CreateAsync();
        var losingHandler = new LoseTheResponseOfRequest(2) { InnerHandler = new HttpClientHandler { AllowAutoRedirect = false } };
        var clientWithLostResponses = CreateSeatsioClient(secretKey, new HttpClient(losingHandler));

        var first = await clientWithLostResponses.Events.CreateAsync(chart.Key); // the client learns that the server honors keys
        var second = await clientWithLostResponses.Events.CreateAsync(chart.Key); // response lost, retried with the same key, replayed

        Assert.Equal(3, losingHandler.Requests);
        var events = await client.Events.ListAllAsync().ToListAsync();
        Assert.Equal(new[] { first.Id, second.Id }.Order(), events.Select(e => e.Id).Order());
    }

    private class LoseTheResponseOfRequest(int requestToLose) : DelegatingHandler
    {
        private int _requests;

        public int Requests => _requests;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (Interlocked.Increment(ref _requests) == requestToLose)
            {
                response.Dispose();
                throw new HttpRequestException(HttpRequestError.ResponseEnded, "The response was lost");
            }

            return response;
        }
    }
}
