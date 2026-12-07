using System;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using RestSharp.Interceptors;

namespace SeatsioDotNet.Idempotency;

// Reads the body of one attempt's answer once its headers have arrived, so that the status of an answer whose body
// fails to read is not lost: HttpClient drops the headers when buffering the body fails inside SendAsync. The body
// is read within what is left of the request timeout.
internal sealed class BodyBuffering : Interceptor
{
    private readonly TimeSpan _timeout;
    private readonly Stopwatch _sinceStart = Stopwatch.StartNew();

    public BodyBuffering(TimeSpan timeout)
    {
        _timeout = timeout;
    }

    public bool Answered { get; private set; }
    public IdempotencyKeyStatus? Status { get; private set; }
    public Uri AnsweredFrom { get; private set; }
    public Exception Failure { get; private set; }
    public bool TimedOut { get; private set; }

    public override async ValueTask AfterHttpRequest(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        Answered = true;
        Status = IdempotencyKeyStatusParser.Parse(response.Headers.TryGetValues(IdempotencyKeyStatusParser.HeaderName, out var values)
            ? values.FirstOrDefault()
            : null);
        AnsweredFrom = response.RequestMessage?.RequestUri;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_timeout != Timeout.InfiniteTimeSpan)
        {
            timeout.CancelAfter(_timeout - _sinceStart.Elapsed is var left && left > TimeSpan.Zero ? left : TimeSpan.Zero);
        }

        try
        {
            await response.Content.ReadAsByteArrayAsync(timeout.Token);
        }
        catch (Exception e)
        {
            Failure = e;
            TimedOut = e is OperationCanceledException && !cancellationToken.IsCancellationRequested;
            response.Dispose();
            throw new BodyFailedException(e);
        }
    }

    public sealed class BodyFailedException : Exception
    {
        public BodyFailedException(Exception cause) : base("The response body could not be read", cause)
        {
        }
    }
}
