using System;
using RestSharp;

namespace SeatsioDotNet.Idempotency;

internal sealed class WriteCall
{
    private readonly SharedIdempotencyState _state;
    private readonly long _ignoredCountAtStart;
    private readonly KeyHistory _keyHistory;
    private readonly IdempotencyKeyWindow _ownWindow;

    // boundingWindow: the earliest window of an earlier write with the same chosen key, recorded or still in
    // flight. That write may have run, so this one starts as if it may have run too.
    public WriteCall(SharedIdempotencyState state, string route, KeyHistory keyHistory, IdempotencyKeyWindow boundingWindow)
    {
        _state = state;
        Route = route;
        _ignoredCountAtStart = state.IgnoredCount;
        _keyHistory = keyHistory;
        _ownWindow = new IdempotencyKeyWindow(state.Clock);
        MayHaveRun = boundingWindow != null;
        _keyHistory?.Sending(_ownWindow);
    }

    public string Route { get; }
    // The earliest window that bounds this write: its own, or that of an earlier write with the same chosen key.
    public IdempotencyKeyWindow Window => _keyHistory?.EarliestWindowBounding(_ownWindow) ?? _ownWindow;
    public bool MayHaveRun { get; private set; }

    // The server answered that this write's key is in use: it is handling the key, whatever the route is known for.
    private bool _keySeenInUse;

    public bool RouteHonorsKeys => _state.HonorsKeys(Route);

    public bool MayRetryAfterTransportFailure(bool neverSent)
    {
        if (neverSent)
        {
            return true;
        }

        MayHaveRun = true;
        _keyHistory?.WriteMayHaveReachedServer(_ownWindow);
        return RouteHonorsKeys;
    }

    public void Answered(RestResponse response, IdempotencyKeyStatus? status)
    {
        _state.Remember(Route, status, _ignoredCountAtStart);
        _keyHistory?.WriteMayHaveReachedServer(_ownWindow);
        var statusCode = (int) response.StatusCode;
        if (ResponseInspection.IsKeyInUse(response))
        {
            _keySeenInUse = true;
        }

        if (_keySeenInUse || (statusCode >= 300 && statusCode < 400))
        {
            MayHaveRun = true;
        }
    }

    // The headers arrived but the body could not be read: the write reached the server, and the status it
    // carries counts, before deciding whether to resend.
    public void AnsweredWithoutBody(IdempotencyKeyStatus? status)
    {
        _state.Remember(Route, status, _ignoredCountAtStart);
        _keyHistory?.WriteMayHaveReachedServer(_ownWindow);
    }

    // The status of a redirected write comes from the redirect's target, so it can take trust away from the
    // route but never give it.
    public void Redirected(IdempotencyKeyStatus? status)
    {
        if (status == IdempotencyKeyStatus.Ignored)
        {
            _state.Remember(Route, status, _ignoredCountAtStart);
        }

        _keyHistory?.WriteMayHaveReachedServer(_ownWindow);
        MayHaveRun = true;
    }

    public void Finished()
    {
        _keyHistory?.Done(_ownWindow);
    }

    // A write that may have run is only resent while the server is known to honor its key: the route honors keys,
    // or the server said this key is in use. Checked again before every resend, so trust withdrawn since the write
    // started stops it, whether that came during the backoff, as this write's own retryable answer, or before a
    // write that inherited a window from an earlier one. An ignored answer since the write started always stops it.
    public bool MayRetryAfter(TimeSpan delay)
    {
        if (MayHaveRun && (_state.IgnoredCount != _ignoredCountAtStart || !(RouteHonorsKeys || _keySeenInUse)))
        {
            return false;
        }

        var window = Window;
        return (!MayHaveRun && window == _ownWindow) || window.IsOpenAfter(delay);
    }

    // The window a client derived from this write's exception must keep: set when this write may have run, or
    // when an earlier write with the same chosen key bounds it, even if this write's own outcome is known.
    public bool WindowBoundsTheKey => MayHaveRun || Window != _ownWindow;
}
