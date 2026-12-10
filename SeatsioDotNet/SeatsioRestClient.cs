using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RestSharp;
using RestSharp.Serializers;
using RestSharp.Serializers.Json;
using SeatsioDotNet;
using SeatsioDotNet.Util;

/// <summary>
/// Sends every write (any request other than <c>GET</c>, <c>HEAD</c> or <c>OPTIONS</c>) with an
/// <c>Idempotency-Key</c>, and retries failed requests. The server executes a write at most once per key, so a write is
/// retried with the same key whenever it may or may not have reached the server.
/// </summary>
public class SeatsioRestClient : RestClient, IRestClient
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";
    public const int DefaultMaxRetries = 5;

    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(30);
    // Well inside the 10 minutes for which the server remembers an idempotency key
    private static readonly TimeSpan RetryDeadline = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);
    private static readonly ConditionalWeakTable<RestRequest, SeatsioException> Failures = new();

    private readonly RestClientOptions _options;
    private readonly HttpClient _httpClient;
    private readonly IRetryClock _clock;
    private readonly Guid? _idempotencyKey;
    private readonly RestClient _reads;
    // Only the retry loop may resend a write, and a redirect on a write is an error, not something to follow.
    private readonly RestClient _writes;

    internal int MaxRetries { get; set; }

    public SeatsioRestClient(RestClientOptions restClientOptions, int maxRetries = DefaultMaxRetries, HttpClient httpClient = null)
        : this(restClientOptions, httpClient ?? CreateHttpClient(), maxRetries, SystemRetryClock.Instance, null)
    {
    }

    internal SeatsioRestClient(RestClientOptions options, HttpClient httpClient, int maxRetries, IRetryClock clock, Guid? idempotencyKey)
        : base(httpClient, options, configureSerialization: ConfigureSerialization)
    {
        _options = options;
        _httpClient = httpClient;
        _clock = clock;
        _idempotencyKey = idempotencyKey;
        MaxRetries = maxRetries;
        _reads = new RestClient(httpClient, InnerOptions(options, options.RedirectOptions, options.Interceptors ?? new()),
            configureSerialization: ConfigureSerialization);
        _writes = new RestClient(httpClient, InnerOptions(options, new RedirectOptions { FollowRedirects = false },
            (options.Interceptors ?? new()).Append(WriteContent.Instance).ToList()), configureSerialization: ConfigureSerialization);
    }

    // A client that sends idempotencyKey with every write, with the same settings as this one.
    internal SeatsioRestClient WithIdempotencyKey(Guid idempotencyKey)
    {
        var client = new SeatsioRestClient(_options, _httpClient, MaxRetries, _clock, idempotencyKey);
        foreach (var parameter in DefaultParameters)
        {
            client.DefaultParameters.AddParameter(parameter);
        }

        return client;
    }

    public static JsonSerializerOptions SeatsioJsonSerializerOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new DateOnlyConverter());
        options.Converters.Add(new ObjectToInferredTypesConverter());
        return options;
    }

    // The exception for a request that failed, after all retries.
    internal static bool TryGetFailure(RestResponse response, out SeatsioException failure)
    {
        failure = null;
        return response.Request != null && Failures.TryGetValue(response.Request, out failure);
    }

    public new Task<RestResponse> ExecuteAsync(RestRequest request, CancellationToken cancellationToken = default)
    {
        return ((IRestClient) this).ExecuteAsync(request, cancellationToken);
    }

    async Task<RestResponse> IRestClient.ExecuteAsync(RestRequest request, CancellationToken cancellationToken)
    {
        var response = await ExecuteWithRetriesAsync(request, cancellationToken);
        if (Options.ThrowOnAnyError && Failures.TryGetValue(request, out var failure))
        {
            throw failure;
        }

        return response;
    }

    public new Task<Stream> DownloadStreamAsync(RestRequest request, CancellationToken cancellationToken = default)
    {
        return ((IRestClient) this).DownloadStreamAsync(request, cancellationToken);
    }

    async Task<Stream> IRestClient.DownloadStreamAsync(RestRequest request, CancellationToken cancellationToken)
    {
        var response = await ExecuteWithRetriesAsync(request, cancellationToken);
        if (Failures.TryGetValue(request, out var failure))
        {
            return Options.ThrowOnAnyError ? throw failure : null;
        }

        return new MemoryStream(response.RawBytes ?? Array.Empty<byte>(), false);
    }

    private async Task<RestResponse> ExecuteWithRetriesAsync(RestRequest request, CancellationToken cancellationToken)
    {
        Failures.Remove(request);
        var isWrite = IsWrite(request.Method);
        Guid? key = null;
        if (isWrite)
        {
            key = _idempotencyKey ?? Guid.NewGuid();
            request.AddOrUpdateHeader(IdempotencyKeyHeader, key.Value.ToString());
        }

        AddMissingDefaultParameters(request);
        var client = isWrite ? _writes : _reads;
        var deadline = _clock.Elapsed + RetryDeadline;
        var interceptors = request.Interceptors?.ToList();
        // Set by an attempt that may have run, and kept until a later attempt gets a definite answer
        var outcomeIsUnknown = false;
        for (var retryCount = 0;; retryCount++)
        {
            // RestSharp adds the client's interceptors to the request's own every time it sends it
            request.Interceptors = interceptors?.ToList();
            var response = await client.ExecuteAsync(request, cancellationToken);

            if ((int) response.StatusCode == 0)
            {
                var failure = response.ErrorException;
                outcomeIsUnknown = outcomeIsUnknown || !ConnectionFailures.NeverSent(failure);
                // A cancelled call isn't retried: the wait before the retry ends right away
                if (!ConnectionFailures.IsRetryable(failure) ||
                    !await WaitBeforeRetry(retryCount, TimeSpan.Zero, deadline, cancellationToken))
                {
                    Failures.AddOrUpdate(request, SeatsioException.FromConnectionFailure(Describe(request), failure, key, outcomeIsUnknown));
                    return response;
                }

                continue;
            }

            if (isWrite && WasRedirected(request, response))
            {
                Failures.AddOrUpdate(request, SeatsioException.FromRedirectedWrite(Describe(request), response.ResponseUri, key.Value));
                return response;
            }

            outcomeIsUnknown = OutcomeIsUnknownAfter(response, outcomeIsUnknown);
            if (!IsRetryable(response) || !await WaitBeforeRetry(retryCount, RetryAfter(response), deadline, cancellationToken))
            {
                var status = (int) response.StatusCode;
                if (status < 200 || status >= 300)
                {
                    Failures.AddOrUpdate(request, SeatsioException.From(response, key, outcomeIsUnknown));
                }

                return response;
            }
        }
    }

    // A 429 says nothing about earlier attempts. Any other answer to a request with the same key is the outcome of the
    // write: unknown for a 5xx, a redirect or a key in use, known for the rest.
    private static bool OutcomeIsUnknownAfter(RestResponse response, bool outcomeWasUnknown)
    {
        var status = (int) response.StatusCode;
        if (status == 429)
        {
            return outcomeWasUnknown;
        }

        return status >= 500 || status < 400 || ErrorResponse.IsIdempotencyKeyInUse(response);
    }

    private static bool IsRetryable(RestResponse response)
    {
        var status = (int) response.StatusCode;
        return status == 429 || status >= 500 || ErrorResponse.IsIdempotencyKeyInUse(response);
    }

    private async Task<bool> WaitBeforeRetry(int retryCount, TimeSpan retryAfter, TimeSpan deadline, CancellationToken cancellationToken)
    {
        if (retryCount >= MaxRetries || retryAfter > MaxRetryAfter)
        {
            return false;
        }

        var backoff = (long) Math.Min(Math.Pow(2, retryCount + 2) * 100, RetryDeadline.TotalMilliseconds);
        var delay = TimeSpan.FromMilliseconds(backoff / 2 + Random.Shared.NextInt64(backoff / 2 + 1));
        if (retryAfter > delay)
        {
            delay = retryAfter;
        }

        if (_clock.Elapsed + delay > deadline)
        {
            return false;
        }

        try
        {
            await _clock.SleepAsync(delay, cancellationToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    // Retry-After in seconds. A value too large to represent counts as longer than any wait.
    private static TimeSpan RetryAfter(RestResponse response)
    {
        var value = response.Headers?
            .FirstOrDefault(h => string.Equals(h.Name, "Retry-After", StringComparison.OrdinalIgnoreCase))?
            .Value?.ToString();
        if (value == null || !decimal.TryParse(value.Trim(), System.Globalization.NumberStyles.None, null, out var seconds))
        {
            return TimeSpan.Zero;
        }

        return seconds > (decimal) MaxRetryAfter.TotalSeconds ? TimeSpan.MaxValue : TimeSpan.FromSeconds((double) seconds);
    }

    internal static bool IsWrite(Method method) => method is not (Method.Get or Method.Head or Method.Options);

    // The SDK's own clients add their default headers to this client, which the inner clients don't have.
    private void AddMissingDefaultParameters(RestRequest request)
    {
        foreach (var parameter in DefaultParameters.Where(p => request.Parameters.TryFind(p.Name!) == null).ToList())
        {
            request.AddParameter(parameter);
        }
    }

    // A caller's HttpClient may follow redirects in its handler, which RestSharp can't switch off.
    private bool WasRedirected(RestRequest request, RestResponse response)
    {
        if (response.ResponseUri == null)
        {
            return false;
        }

        try
        {
            return this.BuildUri(request).GetLeftPart(UriPartial.Path) != response.ResponseUri.GetLeftPart(UriPartial.Path);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private string Describe(RestRequest request)
    {
        string url;
        try
        {
            url = this.BuildUri(request).ToString();
        }
        catch (Exception)
        {
            url = request.Resource;
        }

        return request.Method + " " + url;
    }

    // The caller's options, without ThrowOnAnyError: RestSharp would throw on the first 429 and stop the retries.
    private static RestClientOptions InnerOptions(RestClientOptions options, RedirectOptions redirectOptions, List<RestSharp.Interceptors.Interceptor> interceptors)
    {
        var copy = new RestClientOptions();
        foreach (var property in typeof(RestClientOptions).GetProperties().Where(p => p.CanRead && p.CanWrite))
        {
            if (property.Name is not (nameof(RestClientOptions.FollowRedirects) or nameof(RestClientOptions.MaxRedirects)))
            {
                property.SetValue(copy, property.GetValue(options));
            }
        }

        copy.RedirectOptions = redirectOptions;
        copy.Interceptors = interceptors;
        copy.ThrowOnAnyError = false;
        return copy;
    }

    private static void ConfigureSerialization(SerializerConfig config)
    {
        config.UseSerializer(() => new SystemTextJsonSerializer(SeatsioJsonSerializerOptions()));
    }

    // Writes must not follow redirects, so the handler doesn't. A connect timeout shorter than the request timeout
    // makes a hanging connect fail as never sent rather than as a timeout.
    internal static HttpClient CreateHttpClient()
    {
        return new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = ConnectTimeout });
    }
}
