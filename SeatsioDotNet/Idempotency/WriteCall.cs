using System;
using RestSharp;

namespace SeatsioDotNet.Idempotency;

internal sealed class WriteCall
{
    private readonly SharedIdempotencyState _state;
    private readonly long _ignoredCountAtStart;
    private readonly KeyHistory _keyHistory;

    public WriteCall(SharedIdempotencyState state, string route, KeyHistory keyHistory, IdempotencyKeyWindow inheritedWindow)
    {
        _state = state;
        Route = route;
        _ignoredCountAtStart = state.IgnoredCount;
        _keyHistory = keyHistory;
        Window = inheritedWindow ?? new IdempotencyKeyWindow(state.Clock);
        MayHaveRun = inheritedWindow != null;
    }

    public string Route { get; }
    public IdempotencyKeyWindow Window { get; }
    public bool MayHaveRun { get; private set; }

    public bool RouteHonorsKeys => _state.HonorsKeys(Route);

    public bool MayRetryAfterTransportFailure(bool neverSent)
    {
        if (neverSent)
        {
            return true;
        }

        MayHaveRun = true;
        _keyHistory?.WriteMayHaveReachedServer(Window);
        return RouteHonorsKeys;
    }

    public void Answered(RestResponse response, IdempotencyKeyStatus? status)
    {
        _state.Remember(Route, status, _ignoredCountAtStart);
        _keyHistory?.WriteMayHaveReachedServer(Window);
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
