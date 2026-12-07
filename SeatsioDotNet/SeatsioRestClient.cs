using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RestSharp;
using RestSharp.Serializers;
using RestSharp.Serializers.Json;
using SeatsioDotNet;
using SeatsioDotNet.Idempotency;

public class SeatsioRestClient : RestClient, IRestClient
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";
    public const int DefaultMaxRetries = 5;

    private static readonly TimeSpan NeverSentRetryWindow = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ConnectTimeout = RequestTimeout / 2;
    private static readonly ConditionalWeakTable<RestRequest, SeatsioException> Failures = new();
    internal static readonly JsonSerializerOptions SharedJsonSerializerOptions = SeatsioJsonSerializerOptions();

    private readonly RestClientOptions _options;
    private readonly HttpClient _httpClient;
    private readonly RestClient _readClient;
    private readonly RestClient _writeClient;
    private readonly Guid? _idempotencyKey;
    private readonly KeyHistory _keyHistory;
    private readonly long? _ignoredCountOfTheException;

    internal SharedIdempotencyState State { get; }

    public SeatsioRestClient(RestClientOptions restClientOptions, int maxRetries = DefaultMaxRetries, HttpClient httpClient = null)
        : this(restClientOptions, httpClient ?? CreateHttpClient(), new SharedIdempotencyState(maxRetries, SystemRetryClock.Instance), null, null)
    {
    }

    internal SeatsioRestClient(RestClientOptions restClientOptions, HttpClient httpClient, SharedIdempotencyState state,
        Guid? idempotencyKey, IdempotencyKeyWindow inheritedWindow, long? ignoredCountOfTheException = null)
        : base(httpClient, restClientOptions, configureSerialization: ConfigureSerialization)
    {
        _options = restClientOptions;
        _httpClient = httpClient;
        _readClient = new RestClient(httpClient, InnerClientOptions(restClientOptions, restClientOptions.RedirectOptions),
            configureSerialization: ConfigureSerialization);
        _writeClient = new RestClient(httpClient, InnerClientOptions(restClientOptions, new RedirectOptions { FollowRedirects = false }),
            configureSerialization: ConfigureSerialization);
        State = state;
        _idempotencyKey = idempotencyKey;
        _keyHistory = idempotencyKey != null ? new KeyHistory(inheritedWindow) : null;
        _ignoredCountOfTheException = ignoredCountOfTheException;
    }

    // ignoredCountOfTheException: set for a client derived from an exception. Its writes are not sent once the
    // server has answered ignored since that exception was thrown.
    internal SeatsioRestClient Derive(Guid idempotencyKey, IdempotencyKeyWindow inheritedWindow, long? ignoredCountOfTheException = null)
    {
        var derived = new SeatsioRestClient(_options, _httpClient, State, idempotencyKey, inheritedWindow, ignoredCountOfTheException);
        foreach (var parameter in DefaultParametersMissingFrom(derived.DefaultParameters))
        {
            derived.DefaultParameters.AddParameter(parameter);
        }

        return derived;
    }

    public static JsonSerializerOptions SeatsioJsonSerializerOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new DateOnlyConverter());
        options.Converters.Add(new ObjectToInferredTypesConverter());
        return options;
    }

    internal static bool TryGetFailure(RestResponse response, out SeatsioException failure)
    {
        failure = null;
        return response.Request != null && Failures.TryGetValue(response.Request, out failure);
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

    private async Task<RestResponse> ExecuteWithRetriesAsync(RestRequest request, CancellationToken cancellationToken)
    {
        Failures.Remove(request);
        var call = IsWrite(request.Method) ? PrepareWrite(request) : null;
        try
        {
            return await ExecuteWithRetriesAsync(request, call, cancellationToken);
        }
        finally
        {
            call?.Finished();
        }
    }

    private async Task<RestResponse> ExecuteWithRetriesAsync(RestRequest request, WriteCall call, CancellationToken cancellationToken)
    {
        var innerClient = call != null ? _writeClient : _readClient;
        AddMissingDefaultParameters(request, innerClient);
        var key = call != null ? (Guid?) Guid.Parse(request.Parameters.TryFind(IdempotencyKeyHeader)!.Value!.ToString()!) : null;
        var start = State.Clock.Elapsed;
        var callerInterceptors = request.Interceptors?.ToList();
        var handlerMaxRetries = HandlerMaxRetries.StartCall();

        for (var retryCount = 0;; retryCount++)
        {
            var body = new BodyBuffering(BodyTimeout(request));
            request.CompletionOption = HttpCompletionOption.ResponseHeadersRead;
            request.Interceptors = new List<RestSharp.Interceptors.Interceptor> { body }.Concat(callerInterceptors ?? Enumerable.Empty<RestSharp.Interceptors.Interceptor>()).ToList();
            RestResponse response;
            try
            {
                response = await innerClient.ExecuteAsync(request, cancellationToken);
            }
            catch (BodyBuffering.BodyFailedException) when (body.Failure != null)
            {
                response = new RestResponse(request)
                {
                    ResponseStatus = body.TimedOut ? ResponseStatus.TimedOut : ResponseStatus.Error,
                    ErrorMessage = body.Failure.Message,
                    ErrorException = body.Failure
                };
                if (call != null && WasRedirected(request, body.AnsweredFrom))
                {
                    call.Redirected(body.Status);
                    Fail(request, call, SeatsioException.FromRedirectedWrite(
                        request.Method + " " + DescribeUrl(request), body.AnsweredFrom, key, call.Window));
                    return response;
                }

                call?.AnsweredWithoutBody(body.Status);
                var mayRetryAfterLostBody = call?.MayRetryAfterTransportFailure(false) ?? false;
                if (!cancellationToken.IsCancellationRequested && mayRetryAfterLostBody &&
                    await WaitBeforeRetry(retryCount, State.MaxRetriesFor(handlerMaxRetries), call, null, TimeSpan.Zero, cancellationToken))
                {
                    continue;
                }

                Fail(request, call, SeatsioException.FromConnectionFailure(
                    request.Method + " " + DescribeUrl(request), body.Failure, body.TimedOut, false, key,
                    call?.RouteHonorsKeys ?? false, call?.MayHaveRun ?? false, call?.Window));
                return response;
            }

            if ((int) response.StatusCode == 0)
            {
                var neverSent = NeverSent(response.ErrorException);
                if (!cancellationToken.IsCancellationRequested)
                {
                    var mayRetry = (call?.MayRetryAfterTransportFailure(neverSent) ?? neverSent) && !RejectedBeforeSending(response.ErrorException);
                    TimeSpan? deadline = neverSent ? start + NeverSentRetryWindow : null;
                    if (mayRetry && await WaitBeforeRetry(retryCount, State.MaxRetriesFor(handlerMaxRetries), call, deadline, TimeSpan.Zero, cancellationToken))
                    {
                        continue;
                    }
                }
                else if (call != null && !neverSent)
                {
                    call.MayRetryAfterTransportFailure(false);
                }

                Fail(request, call, SeatsioException.FromConnectionFailure(
                    request.Method + " " + DescribeUrl(request), response.ErrorException,
                    response.ErrorException is OperationCanceledException && !neverSent, neverSent, key,
                    call?.RouteHonorsKeys ?? false, call?.MayHaveRun ?? false, call?.Window));
                return response;
            }

            var status = ResponseInspection.Status(response);
            if (call != null && WasRedirected(request, response.ResponseUri))
            {
                call.Redirected(status);
                Fail(request, call, SeatsioException.FromRedirectedWrite(
                    request.Method + " " + DescribeUrl(request), response.ResponseUri, key, call.Window));
                return response;
            }

            call?.Answered(response, status);
            if (!ResponseInspection.IsRetryable(response) ||
                !await WaitBeforeRetry(retryCount, State.MaxRetriesFor(handlerMaxRetries), call, null, ResponseInspection.RetryAfter(response), cancellationToken))
            {
                var statusCode = (int) response.StatusCode;
                if (statusCode < 200 || statusCode >= 300)
                {
                    Fail(request, call, SeatsioException.From(response, key,
                        call?.RouteHonorsKeys ?? false, call?.MayHaveRun ?? false, call?.Window));
                }

                return response;
            }
        }
    }

    public new Task<RestResponse> ExecuteAsync(RestRequest request, CancellationToken cancellationToken = default)
    {
        return ((IRestClient) this).ExecuteAsync(request, cancellationToken);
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

    public new Task<Stream> DownloadStreamAsync(RestRequest request, CancellationToken cancellationToken = default)
    {
        return ((IRestClient) this).DownloadStreamAsync(request, cancellationToken);
    }

    private WriteCall PrepareWrite(RestRequest request)
    {
        var boundingWindow = _keyHistory?.EarliestWindowBounding(null);
        if (boundingWindow != null)
        {
            if (!boundingWindow.IsOpen)
            {
                throw WithIgnoredCount(SeatsioException.FromClosedWindow(_idempotencyKey, boundingWindow));
            }

            if (State.IgnoredCount > _ignoredCountOfTheException)
            {
                throw WithIgnoredCount(SeatsioException.FromUntrustedKey(_idempotencyKey, boundingWindow));
            }
        }

        var call = new WriteCall(State, Route(request), _keyHistory, boundingWindow);
        request.AddOrUpdateHeader(IdempotencyKeyHeader, (_idempotencyKey ?? Guid.NewGuid()).ToString());
        return call;
    }

    private void AddMissingDefaultParameters(RestRequest request, RestClient innerClient)
    {
        foreach (var parameter in DefaultParametersMissingFrom(request.Parameters, innerClient.DefaultParameters))
        {
            request.AddParameter(parameter);
        }
    }

    private IEnumerable<Parameter> DefaultParametersMissingFrom(params ParametersCollection[] collections)
    {
        return DefaultParameters.Where(parameter => collections.All(c => c.TryFind(parameter.Name!) == null));
    }

    private async Task<bool> WaitBeforeRetry(int retryCount, int maxRetries, WriteCall call, TimeSpan? deadline, TimeSpan retryAfter,
        CancellationToken cancellationToken)
    {
        if (retryCount >= maxRetries)
        {
            return false;
        }

        var backoff = (1L << (retryCount + 2)) * 100;
        var delay = TimeSpan.FromMilliseconds(backoff / 2 + State.Clock.JitterMs(backoff / 2));
        if (retryAfter > delay)
        {
            delay = retryAfter;
        }

        if (call != null && !call.MayRetryAfter(delay))
        {
            return false;
        }

        if (deadline != null && State.Clock.Elapsed + delay > deadline)
        {
            return false;
        }

        try
        {
            await State.Clock.SleepAsync(delay, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        return MayStillRetry(call, deadline);
    }

    private void Fail(RestRequest request, WriteCall call, SeatsioException exception)
    {
        exception.WindowBoundsTheKey = call?.WindowBoundsTheKey ?? false;
        Failures.AddOrUpdate(request, WithIgnoredCount(exception));
    }

    private SeatsioException WithIgnoredCount(SeatsioException exception)
    {
        exception.IgnoredCountWhenThrown = State.IgnoredCount;
        return exception;
    }

    private bool MayStillRetry(WriteCall call, TimeSpan? deadline) =>
        (call == null || call.MayRetryAfter(TimeSpan.Zero)) && (deadline == null || State.Clock.Elapsed <= deadline);

    internal static bool IsWrite(Method method) => method is not (Method.Get or Method.Head or Method.Options);

    internal string Route(RestRequest request)
    {
        string path;
        try
        {
            path = this.BuildUriWithoutQueryParameters(request).AbsolutePath;
        }
        catch (Exception)
        {
            path = request.Resource;
        }

        return request.Method.ToString().ToUpperInvariant() + " " + path;
    }

    private TimeSpan BodyTimeout(RestRequest request)
    {
        var timeout = request.Timeout ?? _options.Timeout ?? TimeSpan.FromSeconds(100);
        return _httpClient.Timeout != Timeout.InfiniteTimeSpan && _httpClient.Timeout < timeout ? _httpClient.Timeout : timeout;
    }

    private bool WasRedirected(RestRequest request, Uri answeredFrom)
    {
        if (answeredFrom == null)
        {
            return false;
        }

        try
        {
            return this.BuildUri(request).GetLeftPart(UriPartial.Path) != answeredFrom.GetLeftPart(UriPartial.Path);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private string DescribeUrl(RestRequest request)
    {
        try
        {
            return this.BuildUri(request).ToString();
        }
        catch (Exception)
        {
            return request.Resource;
        }
    }

    internal static bool NeverSent(Exception exception) =>
        FailedToConnect(exception) || TimedOutConnecting(exception) || RejectedBeforeSending(exception);

    internal static bool TimedOutConnecting(Exception exception) =>
        exception is OperationCanceledException { InnerException: TimeoutException { InnerException: not OperationCanceledException } };

    internal static bool FailedToConnect(Exception exception)
    {
        for (var e = exception; e != null; e = e.InnerException)
        {
            if (e is HttpRequestException httpRequestException)
            {
                return httpRequestException.HttpRequestError is HttpRequestError.NameResolutionError
                    or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError;
            }
        }

        return false;
    }

    internal static bool RejectedBeforeSending(Exception exception) =>
        exception is NotSupportedException or UriFormatException or ArgumentException;

    internal static RestClientOptions InnerClientOptions(RestClientOptions options, RedirectOptions redirectOptions)
    {
        return new RestClientOptions(options.BaseUrl!)
        {
            AllowMultipleDefaultParametersWithSameName = options.AllowMultipleDefaultParametersWithSameName,
            Authenticator = options.Authenticator,
            AutomaticDecompression = options.AutomaticDecompression,
            BaseHost = options.BaseHost,
            CachePolicy = options.CachePolicy,
            CalculateResponseStatus = options.CalculateResponseStatus,
            ClientCertificates = options.ClientCertificates,
            ConfigureMessageHandler = options.ConfigureMessageHandler,
            CookieContainer = options.CookieContainer,
            Credentials = options.Credentials,
            DisableCharset = options.DisableCharset,
            Encode = options.Encode,
            EncodeQuery = options.EncodeQuery,
            Encoding = options.Encoding,
            Expect100Continue = options.Expect100Continue,
            FailOnDeserializationError = options.FailOnDeserializationError,
            Interceptors = options.Interceptors,
            PreAuthenticate = options.PreAuthenticate,
            Proxy = options.Proxy,
            RemoteCertificateValidationCallback = options.RemoteCertificateValidationCallback,
            SetErrorExceptionOnUnsuccessfulStatusCode = options.SetErrorExceptionOnUnsuccessfulStatusCode,
            ThrowOnAnyError = false,
            ThrowOnDeserializationError = options.ThrowOnDeserializationError,
            Timeout = options.Timeout,
            UseDefaultCredentials = options.UseDefaultCredentials,
            UserAgent = options.UserAgent,
            RedirectOptions = redirectOptions
        };
    }

    private static void ConfigureSerialization(SerializerConfig config)
    {
        config.UseSerializer(() => new SystemTextJsonSerializer(SharedJsonSerializerOptions));
    }

    internal static HttpClient CreateHttpClient() => CreateHttpClient(ConnectTimeout);

    internal static HttpClient CreateHttpClient(TimeSpan connectTimeout,
        Func<DnsEndPoint, CancellationToken, ValueTask<Stream>> connect = null)
    {
        var handler = new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = connectTimeout };
        if (connect != null)
        {
            handler.ConnectCallback = (context, cancellationToken) => connect(context.DnsEndPoint, cancellationToken);
        }

        return new HttpClient(handler);
    }
}
