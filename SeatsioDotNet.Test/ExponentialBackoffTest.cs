using System;
using RestSharp;
using Xunit;

namespace SeatsioDotNet.Test;

public class ExponentialBackoffTest : SeatsioClientTest
{
    [Fact]
    public void AbortsEventuallyIfServerKeepsReturning429()
    {
        var start = DateTimeOffset.Now;
        var client = new SeatsioRestClient(new RestClientOptions(HttpBinUrl));

        var response = client.Execute<object>(new RestRequest("/status/429", Method.Get));

        Assert.Equal(429, (int) response.StatusCode);

        // 5 retries; each waits between half and all of 400, 800, 1600, 3200 and 6400 ms (jitter), so 6200 to 12400 ms in total
        var duration = (DateTimeOffset.Now - start).TotalMilliseconds;
        Assert.True(duration >= 6200);
        Assert.True(duration < 30000);
    }

    [Fact]
    public void AbortsDirectlyIfServerReturnsOtherErrorThan429()
    {
        var start = DateTimeOffset.Now;
        var client = new SeatsioRestClient(new RestClientOptions(HttpBinUrl));

        var response = client.Execute<object>(new RestRequest("/status/400", Method.Get));

        Assert.Equal(400, (int) response.StatusCode);

        var duration = DateTimeOffset.Now.ToUnixTimeSeconds() - start.ToUnixTimeSeconds();
        Assert.True(duration < 2);
    }

    [Fact]
    public void AbortsDirectlyIfServerReturnsError429ButMaxRetries0()
    {
        var start = DateTimeOffset.Now;
        var client = new SeatsioRestClient(new RestClientOptions(HttpBinUrl), 0);

        var response = client.Execute<object>(new RestRequest("/status/429", Method.Get));

        Assert.Equal(429, (int) response.StatusCode);

        var duration = DateTimeOffset.Now.ToUnixTimeSeconds() - start.ToUnixTimeSeconds();
        Assert.True(duration < 2);
    }

    [Fact]
    public void ReturnsSuccessfullyWhenTheServerSendsA429FirstAndThenASuccessfulResponse()
    {
        var client = new SeatsioRestClient(new RestClientOptions(HttpBinUrl));
        for (var i = 0; i < 10; ++i)
        {
            var response = client.Execute<object>(new RestRequest("/status/429:0.25,204:0.75", Method.Get));
            Assert.Equal(204, (int) response.StatusCode);
        }
    }
}