using System;
using RestSharp;

namespace SeatsioDotNet.Idempotency;

/// <summary>The idempotency bookkeeping of one write call, across all its attempts.</summary>
internal sealed class WriteCall
{
    private readonly IdempotencyState _state;
    private readonly long _ignoredCountAtStart;

    public WriteCall(IdempotencyState state, string route, IdempotencyKeyWindow inheritedWindow)
    {
        if (inheritedWindow != null && !inheritedWindow.IsOpen)
        {
            throw new InvalidOperationException(
                "The idempotency key window of the original request has closed: the server may have forgotten the key, so retrying with it could execute the request twice.");
        }

        _state = state;
        Route = route;
        _ignoredCountAtStart = state.IgnoredCount;
        Window = inheritedWindow ?? new IdempotencyKeyWindow(state.Clock);
        MayHaveRun = inheritedWindow != null;
    }

    public string Route { get; }
    public IdempotencyKeyWindow Window { get; }
    public bool MayHaveRun { get; private set; }

    public bool RouteHonorsKeys => _state.HonorsKeys(Route);

    /// <returns>whether the transport failure may be retried</returns>
    public bool Failed(bool neverSent)
    {
        if (neverSent)
        {
            return true;
        }

        MayHaveRun = true;
        return RouteHonorsKeys;
    }

    public void Answered(RestResponse response, IdempotencyKeyStatus? status)
    {
        _state.Remember(Route, status, _ignoredCountAtStart);
        var statusCode = (int) response.StatusCode;
        if (ResponseInspection.IsKeyInUse(response) || (statusCode >= 300 && statusCode < 400))
        {
            MayHaveRun = true;
        }
    }

    public void Redirected()
    {
        MayHaveRun = true;
    }

    public bool MayRetryAfter(TimeSpan delay) => !MayHaveRun || Window.IsOpenAfter(delay);
}
