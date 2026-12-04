using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RestSharp;
using RestSharp.Authenticators;
using RestSharp.Interceptors;
using SeatsioDotNet.Idempotency;
using Xunit;

namespace SeatsioDotNet.Test.Idempotency;

public class RequestsTest : IdempotencyTestBase
{
    private const string NilUuid = "00000000-0000-0000-0000-000000000000";
    private const string Version1Uuid = "6ba7b810-9dad-11d1-80b4-00c04fd430c8";
    private const string Version3Uuid = "a3bb189e-8bf9-3888-9912-ace4e6543002";
    private const string Version4UuidWithWrongVariant = "1b4e28ba-2fa1-4d2b-c83f-b4c0de1f2a10";

    [Fact]
    public async Task ReadsSendNoKey()
    {
        await Read();

        Assert.Null(Handler.Requests.Single().IdempotencyKey);
    }

    [Fact]
    public async Task WritesSendARandomKeyAndTheDefaultHeaders()
    {
        await Write();

        var request = Handler.Requests.Single();
        var key = Guid.Parse(request.IdempotencyKey);
        Assert.Equal('4', key.ToString()[14]);
        Assert.Equal("workspace-key", request.WorkspaceKey);
        Assert.Equal(".NET", request.ClientLib);
    }

    [Fact]
    public async Task EveryRetryOfACallSendsTheSameKeyAndTheNextCallANewOne()
    {
        Handler.Then(HttpStatusCode.TooManyRequests).Then(HttpStatusCode.TooManyRequests).Then(HttpStatusCode.OK);

        await Write();
        await Write();

        var keys = Handler.Requests.Select(r => r.IdempotencyKey).ToList();
        Assert.Equal(4, keys.Count);
        Assert.Single(keys.Take(3).Distinct());
        Assert.NotEqual(keys[0], keys[3]);
    }

    [Fact]
    public async Task AnExplicitKeyIsSentWithEveryWriteOfTheDerivedClientOnly()
    {
        var key = Guid.NewGuid();
        var derived = Client.WithIdempotencyKey(key);

        await Write(derived);
        await Write(derived);
        await Read(derived);
        await Write();

        Assert.Equal(key.ToString(), Handler.Requests[0].IdempotencyKey);
        Assert.Equal(key.ToString(), Handler.Requests[1].IdempotencyKey);
        Assert.Null(Handler.Requests[2].IdempotencyKey);
        Assert.NotEqual(key.ToString(), Handler.Requests[3].IdempotencyKey);
        Assert.Equal("workspace-key", Handler.Requests[0].WorkspaceKey);
    }

    [Theory]
    [InlineData(NilUuid)]
    [InlineData(Version1Uuid)]
    [InlineData(Version3Uuid)]
    [InlineData(Version4UuidWithWrongVariant)]
    public void InvalidKeysAreRejected(string key)
    {
        Assert.Throws<ArgumentException>(() => Client.WithIdempotencyKey(Guid.Parse(key)));
    }

    [Fact]
    public async Task WritesDoNotFollowRedirectsAndTreatThemAsMaybeExecuted()
    {
        Handler.Then(HttpStatusCode.Found, null, r => r.Headers.Location = new Uri(BaseUrl + "/elsewhere"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Single(Handler.Requests);
        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task AWriteRedirectedByTheHttpClientFailsWithAnUnknownOutcome()
    {
        Handler.Then(r =>
        {
            r.RequestUri = new Uri(BaseUrl + "/elsewhere");
            return FakeHandler.Json(HttpStatusCode.OK, "{}");
        });

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Single(Handler.Requests);
        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
        Assert.NotNull(e.IdempotencyKey);
        Assert.Contains("was redirected to " + BaseUrl + "/elsewhere", e.Message);
    }

    [Fact]
    public async Task AnIgnoredStatusOnARedirectedWriteDistrustsEveryRoute()
    {
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("executed"));
        await Write();
        Handler.Then(r =>
        {
            r.RequestUri = new Uri(BaseUrl + "/elsewhere");
            var response = FakeHandler.Json(HttpStatusCode.OK, "{}");
            FakeHandler.Status("ignored")(response);
            return response;
        });

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(1, Client.SharedIdempotencyState.IgnoredCount);
        Assert.False(Client.SharedIdempotencyState.HonorsKeys("POST /charts"));
    }

    [Fact]
    public async Task AnHonoredStatusOnARedirectedWriteDoesNotTrustTheOriginalRoute()
    {
        Handler.Then(r =>
        {
            r.RequestUri = new Uri(BaseUrl + "/elsewhere");
            var response = FakeHandler.Json(HttpStatusCode.OK, "{}");
            FakeHandler.Status("executed")(response);
            return response;
        }).ThenThrow(FakeHandler.ConnectionReset).Then(HttpStatusCode.OK);

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());
        await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.False(Client.SharedIdempotencyState.HonorsKeys("POST /charts"));
        Assert.Equal(2, Handler.Count);
    }

    [Fact]
    public async Task AReadRedirectedByTheHttpClientSucceeds()
    {
        Handler.Then(r =>
        {
            r.RequestUri = new Uri(BaseUrl + "/elsewhere");
            return FakeHandler.Json(HttpStatusCode.OK, "{}");
        });

        await Read();

        Assert.Single(Handler.Requests);
    }

    [Fact]
    public async Task AWriteWithADefaultQueryParameterIsNotARedirect()
    {
        var restClient = new SeatsioRestClient(new RestClientOptions(BaseUrl), new HttpClient(Handler),
            new SharedIdempotencyState(SeatsioRestClient.DefaultMaxRetries, Clock), null, null);
        restClient.AddDefaultQueryParameter("a", "1");

        var response = await restClient.ExecuteAsync(new RestRequest("/charts", Method.Post));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(SeatsioRestClient.TryGetFailure(response, out _));
    }

    [Fact]
    public async Task AWriteWhoseQueryTheHttpClientChangedIsNotARedirect()
    {
        Handler.Then(r =>
        {
            r.RequestUri = new Uri(r.RequestUri + "?added=1");
            return FakeHandler.Json(HttpStatusCode.OK, "{}");
        });

        await Write();

        Assert.Single(Handler.Requests);
    }

    [Fact]
    public async Task ReadsFollowRedirects()
    {
        Handler.Then(HttpStatusCode.Found, null, r => r.Headers.Location = new Uri(BaseUrl + "/elsewhere"))
            .Then(HttpStatusCode.OK);

        await Read();

        Assert.Equal("/elsewhere", Handler.Requests[1].Uri.AbsolutePath);
    }
}

public class RequestsBypassTest : IdempotencyTestBase
{
    [Fact]
    public async Task NonGenericCallsGoThroughTheRetryLoopToo()
    {
        Handler.Then(HttpStatusCode.TooManyRequests).Then(HttpStatusCode.OK, "a,b");

        await Client.EventReports.FlatListCsvAsync("eventKey");

        Assert.Equal(2, Handler.Count);
    }

    [Fact]
    public async Task WritesAndDerivedClientsSendEveryHeaderOnce()
    {
        await Write();
        await Write(Client.WithIdempotencyKey(Guid.NewGuid()));
        await Read(Client.WithIdempotencyKey(Guid.NewGuid()));

        foreach (var request in Handler.Requests)
        {
            Assert.All(request.Headers, h => Assert.True(h.Value.Distinct().Count() == h.Value.Length, h.Key + ": " + string.Join(" | ", h.Value)));
            Assert.True(request.Headers.ContainsKey("Authorization"));
            Assert.Equal("workspace-key", request.WorkspaceKey);
            Assert.Equal(".NET", request.ClientLib);
        }
    }

    [Fact]
    public async Task CallingExecuteAsyncOnTheClassGoesThroughTheRetryLoop()
    {
        Handler.Then(HttpStatusCode.TooManyRequests).Then(HttpStatusCode.OK);
        var restClient = new SeatsioRestClient(new RestClientOptions(BaseUrl), new HttpClient(Handler),
            new SharedIdempotencyState(SeatsioRestClient.DefaultMaxRetries, Clock), null, null);

        await restClient.ExecuteAsync(new RestRequest("/charts"));

        Assert.Equal(2, Handler.Count);
    }

    [Fact]
    public async Task WritesUseTheRequestOptionsOfTheClient()
    {
        var interceptor = new CountingInterceptor();
        var options = new RestClientOptions(BaseUrl) { Interceptors = { interceptor } };
        var restClient = new SeatsioRestClient(options, new HttpClient(Handler),
            new SharedIdempotencyState(SeatsioRestClient.DefaultMaxRetries, Clock), null, null);

        await restClient.ExecuteAsync(new RestRequest("/charts", Method.Post));

        Assert.Equal(1, interceptor.Count);
    }

    [Fact]
    public async Task InterceptorsRunOncePerAttempt()
    {
        Handler.Then(HttpStatusCode.TooManyRequests).Then(HttpStatusCode.TooManyRequests).Then(HttpStatusCode.OK);
        var clientInterceptor = new CountingInterceptor();
        var requestInterceptor = new CountingInterceptor();
        var restClient = NewRestClient(new RestClientOptions(BaseUrl) { Interceptors = { clientInterceptor } });
        var request = new RestRequest("/charts", Method.Post) { Interceptors = new List<Interceptor> { requestInterceptor } };

        await restClient.ExecuteAsync(request);

        Assert.Equal(3, Handler.Count);
        Assert.Equal(3, clientInterceptor.Count);
        Assert.Equal(3, requestInterceptor.Count);
    }

    [Theory]
    [InlineData(Method.Put)]
    [InlineData(Method.Patch)]
    [InlineData(Method.Delete)]
    public async Task EveryMethodOtherThanAReadIsAWrite(Method method)
    {
        Handler.Then(HttpStatusCode.Found, null, r => r.Headers.Location = new Uri(BaseUrl + "/elsewhere"));

        var response = await NewRestClient(new RestClientOptions(BaseUrl)).ExecuteAsync(new RestRequest("/charts", method));

        Assert.NotNull(Handler.Requests.Single().IdempotencyKey);
        Assert.True(SeatsioRestClient.TryGetFailure(response, out var failure));
        Assert.True(failure.OutcomeIsUnknown);
    }

    [Fact]
    public async Task DeletesOfTheSdkAreWrites()
    {
        Handler.Then(HttpStatusCode.Found, null, r => r.Headers.Location = new Uri(BaseUrl + "/elsewhere"));

        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Client.Events.DeleteAsync("eventKey"));

        Assert.NotNull(Handler.Requests.Single().IdempotencyKey);
        Assert.True(e.OutcomeIsUnknown);
    }

    [Theory]
    [InlineData(Method.Get)]
    [InlineData(Method.Post)]
    public async Task ThrowOnAnyErrorDoesNotStopTheRetries(Method method)
    {
        Handler.Then(HttpStatusCode.TooManyRequests).Then(HttpStatusCode.OK);

        var response = await NewRestClient(new RestClientOptions(BaseUrl) { ThrowOnAnyError = true })
            .ExecuteAsync(new RestRequest("/charts", method));

        Assert.Equal(2, Handler.Count);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ThrowOnAnyErrorThrowsTheSeatsioExceptionOnceTheRetriesFail()
    {
        Handler.Always(_ => FakeHandler.Json(HttpStatusCode.TooManyRequests, "{}"));
        var restClient = NewRestClient(new RestClientOptions(BaseUrl) { ThrowOnAnyError = true });

        var e = await Assert.ThrowsAsync<RateLimitExceededException>(() => restClient.ExecuteAsync(new RestRequest("/charts", Method.Post)));

        Assert.Equal(SeatsioRestClient.DefaultMaxRetries + 1, Handler.Count);
        Assert.NotNull(e.IdempotencyKey);
    }

    private static readonly string[] OptionsNotCopiedToTheInnerClients =
    {
        nameof(RestClientOptions.RedirectOptions), nameof(RestClientOptions.FollowRedirects),
        nameof(RestClientOptions.MaxRedirects), nameof(RestClientOptions.ThrowOnAnyError)
    };

    [Fact]
    public void TheInnerClientsGetEveryOptionOfTheClientExceptRedirectsAndThrowOnAnyError()
    {
        var options = new RestClientOptions(BaseUrl)
        {
            AllowMultipleDefaultParametersWithSameName = true,
            Authenticator = new HttpBasicAuthenticator("user", "password"),
            AutomaticDecompression = DecompressionMethods.Deflate,
            BaseHost = "host",
            CachePolicy = new CacheControlHeaderValue { NoCache = true },
            CalculateResponseStatus = _ => ResponseStatus.Completed,
            ClientCertificates = new X509CertificateCollection(),
            ConfigureMessageHandler = handler => handler,
            CookieContainer = new CookieContainer(),
            Credentials = new NetworkCredential("user", "password"),
            DisableCharset = true,
            Encode = value => value,
            EncodeQuery = (value, _) => value,
            Encoding = Encoding.Latin1,
            Expect100Continue = true,
            FailOnDeserializationError = false,
            Interceptors = new List<Interceptor> { new CountingInterceptor() },
            PreAuthenticate = true,
            Proxy = new WebProxy(),
            RemoteCertificateValidationCallback = (_, _, _, _) => true,
            SetErrorExceptionOnUnsuccessfulStatusCode = false,
            ThrowOnAnyError = true,
            ThrowOnDeserializationError = true,
            Timeout = TimeSpan.FromSeconds(3),
            UseDefaultCredentials = true,
            UserAgent = "agent"
        };
        var redirectOptions = new RedirectOptions { FollowRedirects = false };

        var copy = SeatsioRestClient.InnerClientOptions(options, redirectOptions);

        var defaults = new RestClientOptions();
        foreach (var property in typeof(RestClientOptions).GetProperties()
                     .Where(p => p.CanWrite && !OptionsNotCopiedToTheInnerClients.Contains(p.Name)))
        {
            Assert.True(!Equals(property.GetValue(defaults), property.GetValue(options)),
                $"Give {property.Name} a value other than its default in this test");
            Assert.Equal(property.GetValue(options), property.GetValue(copy));
        }

        Assert.Same(redirectOptions, copy.RedirectOptions);
        Assert.False(copy.ThrowOnAnyError);
    }

    [Fact]
    public async Task DownloadingAStreamGoesThroughTheRetryLoop()
    {
        Handler.Then(HttpStatusCode.TooManyRequests).Then(HttpStatusCode.OK, "content");
        var restClient = NewRestClient(new RestClientOptions(BaseUrl));

        await using var stream = await restClient.DownloadStreamAsync(new RestRequest("/charts"));

        Assert.Equal(2, Handler.Count);
        Assert.Equal("content", await new System.IO.StreamReader(stream!).ReadToEndAsync());
    }

    [Fact]
    public async Task DownloadingDataThroughTheInterfaceGoesThroughTheRetryLoop()
    {
        Handler.Then(HttpStatusCode.TooManyRequests).Then(HttpStatusCode.OK, "content");
        IRestClient restClient = NewRestClient(new RestClientOptions(BaseUrl));

        var data = await restClient.DownloadDataAsync(new RestRequest("/charts"));

        Assert.Equal(2, Handler.Count);
        Assert.Equal("content", Encoding.UTF8.GetString(data!));
    }

    [Fact]
    public async Task AFailedDownloadReturnsNull()
    {
        Handler.Then(HttpStatusCode.BadRequest, FakeHandler.Errors("INVALID"));

        var stream = await NewRestClient(new RestClientOptions(BaseUrl)).DownloadStreamAsync(new RestRequest("/charts"));

        Assert.Null(stream);
    }

    [Fact]
    public async Task AFailedDownloadThrowsTheSeatsioExceptionWithThrowOnAnyError()
    {
        Handler.Then(HttpStatusCode.BadRequest, FakeHandler.Errors("INVALID"));
        var restClient = NewRestClient(new RestClientOptions(BaseUrl) { ThrowOnAnyError = true });

        var e = await Assert.ThrowsAsync<SeatsioException>(() => restClient.DownloadStreamAsync(new RestRequest("/charts")));

        Assert.Equal("INVALID", e.Errors[0].Code);
    }

    private SeatsioRestClient NewRestClient(RestClientOptions options)
    {
        return new SeatsioRestClient(options, new HttpClient(Handler),
            new SharedIdempotencyState(SeatsioRestClient.DefaultMaxRetries, Clock), null, null);
    }

    private sealed class CountingInterceptor : Interceptor
    {
        public int Count { get; private set; }

        public override System.Threading.Tasks.ValueTask BeforeHttpRequest(HttpRequestMessage requestMessage, CancellationToken cancellationToken)
        {
            Count++;
            return System.Threading.Tasks.ValueTask.CompletedTask;
        }
    }

    [Fact]
    public void TheRouteExcludesTheQueryString()
    {
        var restClient = new SeatsioRestClient(new RestSharp.RestClientOptions(BaseUrl));
        var request = new RestSharp.RestRequest("/events/{key}/actions/book", RestSharp.Method.Post)
            .AddUrlSegment("key", "abc")
            .AddQueryParameter("expand", "x");

        Assert.Equal("POST /events/abc/actions/book", restClient.Route(request));
    }
}
