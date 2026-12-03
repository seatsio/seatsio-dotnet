using System;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RestSharp;
using RestSharp.Serializers;
using RestSharp.Serializers.Json;
using SeatsioDotNet;
using SeatsioDotNet.Idempotency;

/// <summary>
/// RestSharp client that sends idempotency keys on writes and retries requests when that is safe.
/// Every RestSharp call made through <see cref="IRestClient"/> (including the <c>ExecuteAsync&lt;T&gt;</c>
/// extension methods) runs through the retry loop.
/// </summary>
public class SeatsioRestClient : RestClient, IRestClient
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";
    public const int DefaultMaxRetries = 5;

    private static readonly TimeSpan NeverSentRetryWindow = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5); // shorter than the 10 s request timeout, so it fires first
    private static readonly ConditionalWeakTable<RestRequest, SeatsioException> Failures = new();

    private readonly RestClientOptions _options;
    private readonly HttpClient _httpClient;
    private readonly RestClient _writeClient;
    private readonly Guid? _idempotencyKey;
    private readonly IdempotencyKeyWindow _inheritedWindow;

    internal IdempotencyState State { get; }

    public SeatsioRestClient(RestClientOptions restClientOptions, int maxRetries = DefaultMaxRetries, HttpClient httpClient = null)
        : this(restClientOptions, httpClient ?? CreateHttpClient(), new IdempotencyState(maxRetries, SystemRetryClock.Instance), null, null)
    {
    }

    internal SeatsioRestClient(RestClientOptions restClientOptions, HttpClient httpClient, IdempotencyState state,
        Guid? idempotencyKey, IdempotencyKeyWindow inheritedWindow)
        : base(httpClient, restClientOptions, configureSerialization: ConfigureSerialization)
    {
        _options = restClientOptions;
        _httpClient = httpClient;
        _writeClient = new RestClient(httpClient, WriteOptions(restClientOptions), configureSerialization: ConfigureSerialization);
        State = state;
        _idempotencyKey = idempotencyKey;
        _inheritedWindow = inheritedWindow;
    }

    /// <summary>A client that shares the HTTP stack, default headers and idempotency state, with its own key settings.</summary>
    internal SeatsioRestClient Derive(Guid idempotencyKey, IdempotencyKeyWindow inheritedWindow)
    {
        var derived = new SeatsioRestClient(_options, _httpClient, State, idempotencyKey, inheritedWindow);
        foreach (var parameter in DefaultParameters)
        {
            if (derived.DefaultParameters.TryFind(parameter.Name!) == null)
            {
                derived.DefaultParameters.AddParameter(parameter);
            }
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
        Failures.Remove(request);
        var call = IsWrite(request.Method) ? PrepareWrite(request) : null;
        var key = call != null ? (Guid?) Guid.Parse(request.Parameters.TryFind(IdempotencyKeyHeader)!.Value!.ToString()!) : null;
        var start = State.Clock.Now;

        for (var retryCount = 0;; retryCount++)
        {
            var response = call != null
                ? await _writeClient.ExecuteAsync(request, cancellationToken)
                : await ExecuteOnceAsync(request, cancellationToken);

            if ((int) response.StatusCode == 0)
            {
                var neverSent = NeverSent(response.ErrorException);
                if (!cancellationToken.IsCancellationRequested)
                {
                    var mayRetry = call?.Failed(neverSent) ?? neverSent;
                    TimeSpan? deadline = neverSent ? start + NeverSentRetryWindow : null;
                    if (mayRetry && await WaitBeforeRetry(retryCount, call, deadline, TimeSpan.Zero, cancellationToken))
                    {
                        continue;
                    }
                }
                else if (call != null && !neverSent)
                {
                    call.Failed(false);
                }

                Failures.AddOrUpdate(request, SeatsioException.FromConnectionFailure(
                    request.Method + " " + DescribeUrl(request), response.ErrorException,
                    response.ErrorException is OperationCanceledException, neverSent, key,
                    call?.RouteHonorsKeys ?? false, call?.MayHaveRun ?? false, call?.Window));
                return response;
            }

            var status = ResponseInspection.Status(response);
            call?.Answered(response, status);

            if (!ResponseInspection.IsRetryable(response) ||
                !await WaitBeforeRetry(retryCount, call, null, ResponseInspection.RetryAfter(response), cancellationToken))
            {
                var statusCode = (int) response.StatusCode;
                if (statusCode < 200 || statusCode >= 300)
                {
                    Failures.AddOrUpdate(request, SeatsioException.From(response, key,
                        call?.RouteHonorsKeys ?? false, call?.MayHaveRun ?? false, call?.Window));
                }

                return response;
            }
        }
    }

    /// <summary>Runs <paramref name="request"/> through the retry loop, also when called on this class directly.</summary>
    public new Task<RestResponse> ExecuteAsync(RestRequest request, CancellationToken cancellationToken = default)
    {
        return ((IRestClient) this).ExecuteAsync(request, cancellationToken);
    }

    private Task<RestResponse> ExecuteOnceAsync(RestRequest request, CancellationToken cancellationToken)
    {
        return base.ExecuteAsync(request, cancellationToken);
    }

    private WriteCall PrepareWrite(RestRequest request)
    {
        var call = new WriteCall(State, Route(request), _inheritedWindow);
        request.AddOrUpdateHeader(IdempotencyKeyHeader, (_idempotencyKey ?? Guid.NewGuid()).ToString());
        foreach (var parameter in DefaultParameters)
        {
            if (request.Parameters.TryFind(parameter.Name!) == null && _writeClient.DefaultParameters.TryFind(parameter.Name!) == null)
            {
                request.AddParameter(parameter);
            }
        }

        return call;
    }

    private async Task<bool> WaitBeforeRetry(int retryCount, WriteCall call, TimeSpan? deadline, TimeSpan retryAfter,
        CancellationToken cancellationToken)
    {
        if (retryCount >= State.MaxRetries)
        {
            return false;
        }

        var backoff = (1L << (retryCount + 2)) * 100;
        var delay = TimeSpan.FromMilliseconds(backoff / 2 + State.Clock.Jitter(backoff / 2));
        if (retryAfter > delay)
        {
            delay = retryAfter;
        }

        if (call != null && !call.MayRetryAfter(delay))
        {
            return false;
        }

        if (deadline != null && State.Clock.Now + delay > deadline)
        {
            return false;
        }

        try
        {
            await State.Clock.SleepAsync(delay, cancellationToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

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

    /// <summary>
    /// Whether the request provably did not leave the client: it failed while resolving the host, connecting or
    /// negotiating TLS, or HttpClient rejected it before sending (unsupported scheme, invalid URI). Any other
    /// failure may have happened after the request was sent.
    /// </summary>
    internal static bool NeverSent(Exception exception)
    {
        for (var e = exception; e != null; e = e.InnerException)
        {
            switch (e)
            {
                case HttpRequestException httpRequestException:
                    return httpRequestException.HttpRequestError is HttpRequestError.NameResolutionError
                        or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError;
                case NotSupportedException:
                case UriFormatException:
                case ArgumentException:
                    return e == exception;
            }
        }

        return false;
    }

    private static RestClientOptions WriteOptions(RestClientOptions options)
    {
        return new RestClientOptions(options.BaseUrl!)
        {
            Authenticator = options.Authenticator,
            Timeout = options.Timeout,
            UserAgent = options.UserAgent,
            FollowRedirects = false
        };
    }

    private static void ConfigureSerialization(SerializerConfig config)
    {
        config.UseSerializer(() => new SystemTextJsonSerializer(SeatsioJsonSerializerOptions()));
    }

    internal static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            // RestSharp follows redirects itself, and only for reads
            AllowAutoRedirect = false,
            ConnectCallback = ConnectAsync
        };
        return new HttpClient(handler);
    }

    /// <summary>
    /// Connects with a timeout that surfaces as a connection error rather than as a request timeout, so the
    /// retry loop knows the request was never sent.
    /// </summary>
    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ConnectTimeout);
        try
        {
            await socket.ConnectAsync(context.DnsEndPoint, timeout.Token);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            socket.Dispose();
            throw new SocketException((int) SocketError.TimedOut);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
