using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SeatsioDotNet.Idempotency;

namespace SeatsioDotNet.Test.Idempotency;

internal sealed class FakeClock : IRetryClock
{
    private readonly object _lock = new();
    private TimeSpan _now = TimeSpan.FromHours(1);

    public List<TimeSpan> Sleeps { get; } = new();
    public Func<long, long> JitterFunction { get; set; } = _ => 0;
    public Func<CancellationToken, Task> BeforeSleep { get; set; } = _ => Task.CompletedTask;

    public TimeSpan Elapsed
    {
        get
        {
            lock (_lock)
            {
                return _now;
            }
        }
    }

    public void Advance(TimeSpan duration)
    {
        lock (_lock)
        {
            _now += duration;
        }
    }

    public async Task SleepAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        await BeforeSleep(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Sleeps.Add(delay);
            _now += delay;
        }
    }

    public long JitterMs(long maxMsInclusive) => JitterFunction(maxMsInclusive);
}

internal sealed record RecordedRequest(HttpMethod Method, Uri Uri, string IdempotencyKey, string WorkspaceKey, string ClientLib,
    Dictionary<string, string[]> Headers);

internal sealed class FakeHandler : HttpMessageHandler
{
    private readonly object _lock = new();
    private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _answers = new();
    private Func<HttpRequestMessage, HttpResponseMessage> _last = _ => Json(HttpStatusCode.OK, "{}");

    public List<RecordedRequest> Requests { get; } = new();

    public FakeHandler Then(Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        lock (_lock)
        {
            _answers.Enqueue(answer);
            _last = answer;
        }

        return this;
    }

    public FakeHandler Then(HttpStatusCode status, string body = "{}", Action<HttpResponseMessage> configure = null)
    {
        return Then(_ =>
        {
            var response = Json(status, body);
            configure?.Invoke(response);
            return response;
        });
    }

    public FakeHandler ThenThrow(Func<Exception> exception) => Then(_ => throw exception());

    public FakeHandler Always(Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        lock (_lock)
        {
            _answers.Clear();
            _last = answer;
        }

        return this;
    }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return Requests.Count;
            }
        }
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Func<HttpRequestMessage, HttpResponseMessage> answer;
        lock (_lock)
        {
            Requests.Add(new RecordedRequest(request.Method, request.RequestUri, Header(request, "Idempotency-Key"),
                Header(request, "X-Workspace-Key"), Header(request, "X-Client-Lib"),
                request.Headers.ToDictionary(h => h.Key, h => h.Value.ToArray(), StringComparer.OrdinalIgnoreCase)));
            answer = _answers.Count > 0 ? _answers.Dequeue() : _last;
        }

        var response = answer(request);
        response.RequestMessage = request;
        return Task.FromResult(response);
    }

    private static string Header(HttpRequestMessage request, string name)
    {
        return request.Headers.TryGetValues(name, out var values) ? values.Single() : null;
    }

    public static HttpResponseMessage Json(HttpStatusCode status, string body)
    {
        return new HttpResponseMessage(status)
        {
            Content = body == null ? null : new StringContent(body, Encoding.UTF8, "application/json")
        };
    }

    public static string Errors(params string[] codes)
    {
        return "{\"errors\":[" + string.Join(",", codes.Select(c => "{\"code\":\"" + c + "\",\"message\":\"" + c + " message\"}")) +
               "],\"requestId\":\"req-1\"}";
    }

    public static Action<HttpResponseMessage> Status(string value) => r => r.Headers.TryAddWithoutValidation("Idempotency-Key-Status", value);

    // The status line and headers arrive, but reading the body fails.
    public static HttpResponseMessage BodyFails(HttpStatusCode status, string keyStatus = null)
    {
        var response = new HttpResponseMessage(status) { Content = new FailingContent() };
        if (keyStatus != null)
        {
            Status(keyStatus)(response);
        }

        return response;
    }

    public static Exception ConnectionRefused() => new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused");

    public static Exception ConnectionReset() => new HttpRequestException(HttpRequestError.ResponseEnded, "Connection reset",
        new System.IO.IOException("reset"));
}

internal sealed class FailingContent : HttpContent
{
    protected override Task SerializeToStreamAsync(System.IO.Stream stream, TransportContext context) =>
        throw new System.IO.IOException("The response ended prematurely");

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}
