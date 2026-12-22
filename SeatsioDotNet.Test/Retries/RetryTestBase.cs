using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using RestSharp;
using RestSharp.Authenticators;
using SeatsioDotNet.Util;

namespace SeatsioDotNet.Test.Retries;

public abstract class RetryTestBase : IDisposable
{
    internal readonly FakeServer Server = new();
    internal readonly FakeClock Clock = new();

    internal SeatsioRestClient RestClient(int maxRetries = SeatsioRestClient.MaxRetriesAllowed, string url = null, TimeSpan? timeout = null)
    {
        var options = new RestClientOptions(url ?? Server.Url)
        {
            Authenticator = new HttpBasicAuthenticator("secretKey", null),
            Timeout = timeout ?? TimeSpan.FromSeconds(10)
        };
        return new SeatsioRestClient(options, SeatsioRestClient.CreateHttpClient(), maxRetries, Clock);
    }

    internal SeatsioClient Client(string url = null, HttpClient httpClient = null)
    {
        return new SeatsioClient("secretKey", null, url ?? Server.Url, httpClient, Clock);
    }

    internal SeatsioRestClient ClientThatThrows(Func<Exception> failure, int maxRetries = SeatsioRestClient.MaxRetriesAllowed)
    {
        return new SeatsioRestClient(new RestClientOptions(Server.Url), new HttpClient(new ThrowingHandler(failure)), maxRetries, Clock);
    }

    private sealed class ThrowingHandler(Func<Exception> failure) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            throw failure();
        }
    }

    internal static Task<string> Post(SeatsioRestClient client, string body = "{}") => Send(client, Method.Post, body);

    internal static Task<string> Delete(SeatsioRestClient client) => Send(client, Method.Delete, null);

    internal static Task<string> Get(SeatsioRestClient client) => Send(client, Method.Get, null);

    internal static async Task<string> Send(SeatsioRestClient client, Method method, string body)
    {
        var request = new RestRequest("/", method);
        if (body != null)
        {
            request.AddStringBody(body, ContentType.Json);
        }

        return RestUtil.AssertOkString(await client.ExecuteAsync(request));
    }

    public void Dispose()
    {
        Server.Dispose();
    }
}
