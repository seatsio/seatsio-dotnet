using System;
using System.Net.Http;
using System.Threading.Tasks;
using RestSharp;
using SeatsioDotNet.Util;
using Xunit;

namespace SeatsioDotNet.Test;

public class ErrorHandlingTest : SeatsioClientTest
{
    [Fact]
    public async Task Test4xx()
    {
        var e = await Assert.ThrowsAsync<SeatsioException>(async () =>
            await Client.Events.RetrieveObjectInfoAsync("unexistingEvent", "unexistingObject"));

        Assert.StartsWith("Event not found: unexistingEvent was not found in workspace", e.Message);
        Assert.Equal("EVENT_NOT_FOUND", e.Errors[0].Code);
        Assert.StartsWith("Event not found: unexistingEvent was not found in workspace", e.Errors[0].Message);
        Assert.NotNull(e.RequestId);
    }

    [Fact]
    public void Test5xx()
    {
        var client = new SeatsioRestClient(new RestClientOptions(HttpBinUrl), 0);

        var e = Assert.Throws<SeatsioException>(() => RestUtil.AssertOk(client.Execute<object>(new RestRequest("/status/500"))));

        Assert.Equal("Get " + HttpBinUrl + "/status/500 resulted in a 500 Internal Server Error response. Body: ", e.Message);
    }

    [Fact]
    public async Task WeirdError()
    {
        var e = await Assert.ThrowsAsync<SeatsioException>(() =>
            new SeatsioClient("", null, "unknownProtocol://").Events.RetrieveObjectInfoAsync("unexistingEvent", "unexistingObject"));

        Assert.StartsWith("Error while executing Get ", e.Message);
        Assert.NotNull(e.InnerException);
        Assert.Null(e.Errors);
        Assert.Null(e.RequestId);
    }

    [Fact]
    public async Task TestTimeout()
    {
        var httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromMilliseconds(10)
        };
        var client = CreateSeatsioClient(User.SecretKey, httpClient).SetMaxRetries(0);

        var e = await Assert.ThrowsAsync<SeatsioTimeoutException>(async () =>
            await client.Charts.CreateAsync());

        Assert.Equal("Request timed out", e.Message);
        Assert.IsType<TaskCanceledException>(e.InnerException);
    }
}