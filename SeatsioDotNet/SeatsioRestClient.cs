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

public class SeatsioRestClient : RestClient, IRestClient
{
    internal const string IdempotencyKeyHeader = "Idempotency-Key";
    internal const int DefaultMaxRetries = 5;

    private const int MaxRetriesAfterAFailure = 2;
    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxTotalRetryWait = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ServerKeyLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan RetryDeadline = ServerKeyLifetime / 2;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);
    private static readonly ConditionalWeakTable<RestRequest, SeatsioException> Failures = new();

    private readonly IRetryClock _clock;
    private readonly RestClient _reads;
    private readonly RestClient _writes;

    internal int MaxRetries { get; set; }

    public SeatsioRestClient(RestClientOptions restClientOptions, int maxRetries = DefaultMaxRetries, HttpClient httpClient = null)
        : this(restClientOptions, httpClient ?? CreateHttpClient(), maxRetries, SystemRetryClock.Instance)
    {
    }

    internal SeatsioRestClient(RestClientOptions options, HttpClient httpClient, int maxRetries, IRetryClock clock)
        : base(httpClient, options, configureSerialization: ConfigureSerialization)
    {
        _clock = clock;
        MaxRetries = maxRetries;
        _reads = new RestClient(httpClient, InnerOptions(options, options.RedirectOptions, options.Interceptors ?? new()),
            configureSerialization: ConfigureSerialization);
        _writes = new RestClient(httpClient, InnerOptions(options, new RedirectOptions { FollowRedirects = false },
            (options.Interceptors ?? new()).Append(WriteContent.Instance).ToList()), configureSerialization: ConfigureSerialization);
    }

    public static JsonSerializerOptions SeatsioJsonSerializerOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new DateOnlyConverter());
        options.Converters.Add(new ObjectToInferredTypesConverter());
        return options;
    }

    internal static bool TryGetFailureAfterRetries(RestResponse response, out SeatsioException failure)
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
            key = Guid.NewGuid();
            request.AddOrUpdateHeader(IdempotencyKeyHeader, key.Value.ToString());
        }

        var client = isWrite ? _writes : _reads;
        AddMissingDefaultParameters(request, client);
        var retries = new Retries(_clock.MonotonicElapsed);
        var interceptors = request.Interceptors?.ToList();
        var outcomeIsUnknown = false;
        while (true)
        {
            request.Interceptors = interceptors?.ToList();
            var response = await client.ExecuteAsync(request, cancellationToken);

            if ((int) response.StatusCode == 0)
            {
                var failure = response.ErrorException;
                outcomeIsUnknown = Attempts.OutcomeIsUnknownAfter(failure, outcomeIsUnknown);
                if (!Attempts.IsRetryable(failure, isWrite) ||
                    !await WaitBeforeRetry(retries, true, TimeSpan.Zero, cancellationToken))
                {
                    Failures.AddOrUpdate(request, SeatsioException.FromConnectionFailure(Describe(request), failure, key, outcomeIsUnknown));
                    return response;
                }

                continue;
            }

            if (isWrite && WasRedirected(request, response))
            {
                Failures.AddOrUpdate(request, SeatsioException.FromRedirectedWrite(Describe(request), response, key.Value));
                return response;
            }

            var attempt = new AttemptResponse(response);
            outcomeIsUnknown = Attempts.OutcomeIsUnknownAfter(attempt, outcomeIsUnknown);
            if (!Attempts.IsRetryable(attempt, isWrite) ||
                Attempts.CouldRunAWriteThatMayHaveRunAgain(attempt, isWrite, outcomeIsUnknown) ||
                !await WaitBeforeRetry(retries, !Attempts.ServerAskedToRetryLater(attempt), RetryAfterSeconds(response), cancellationToken))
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

    private sealed class Retries(TimeSpan callStartedAt)
    {
        public readonly TimeSpan Deadline = callStartedAt + RetryDeadline;
        public int Count;
        public int AfterAFailureCount;
        public TimeSpan TotalWait = TimeSpan.Zero;
    }

    private async Task<bool> WaitBeforeRetry(Retries retries, bool afterAFailure, TimeSpan retryAfter, CancellationToken cancellationToken)
    {
        var remaining = MaxTotalRetryWait - retries.TotalWait;
        if (retries.Count >= MaxRetries || remaining <= TimeSpan.Zero)
        {
            return false;
        }

        if (afterAFailure && retries.AfterAFailureCount >= MaxRetriesAfterAFailure)
        {
            return false;
        }

        if (retryAfter > MaxRetryAfter || retryAfter > remaining)
        {
            return false;
        }

        var backoff = (long) Math.Pow(2, retries.Count + 2) * 100;
        var delay = TimeSpan.FromMilliseconds(backoff / 2 + Random.Shared.NextInt64(backoff / 2 + 1));
        if (retryAfter > delay)
        {
            delay = retryAfter;
        }

        if (delay > remaining)
        {
            delay = remaining;
        }

        if (_clock.MonotonicElapsed + delay > retries.Deadline)
        {
            return false;
        }

        try
        {
            await _clock.SleepAsync(delay, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        if (_clock.MonotonicElapsed > retries.Deadline)
        {
            return false;
        }

        retries.Count++;
        retries.AfterAFailureCount += afterAFailure ? 1 : 0;
        retries.TotalWait += delay;
        return true;
    }

    private static TimeSpan RetryAfterSeconds(RestResponse response)
    {
        var value = AttemptResponse.HeaderValue(response, "Retry-After")?.Trim();
        if (string.IsNullOrEmpty(value) || !value.All(char.IsAsciiDigit))
        {
            return TimeSpan.Zero;
        }

        if (!decimal.TryParse(value, System.Globalization.NumberStyles.None, null, out var seconds) || seconds > (decimal) MaxRetryAfter.TotalSeconds)
        {
            return TimeSpan.MaxValue;
        }

        return TimeSpan.FromSeconds((double) seconds);
    }

    internal static bool IsWrite(Method method) => method is not (Method.Get or Method.Head or Method.Options);

    private void AddMissingDefaultParameters(RestRequest request, RestClient innerClient)
    {
        foreach (var parameter in DefaultParameters
                     .Where(p => request.Parameters.TryFind(p.Name!) == null && innerClient.DefaultParameters.TryFind(p.Name!) == null).ToList())
        {
            request.AddParameter(parameter);
        }
    }

    private bool WasRedirected(RestRequest request, RestResponse response)
    {
        if (response.ResponseUri == null || IsRedirect(response))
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

    private static bool IsRedirect(RestResponse response) => (int) response.StatusCode is >= 300 and < 400;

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

    internal static HttpClient CreateHttpClient()
    {
        return new HttpClient(CreateHandler());
    }

    internal static SocketsHttpHandler CreateHandler()
    {
        return new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = ConnectTimeout };
    }
}
