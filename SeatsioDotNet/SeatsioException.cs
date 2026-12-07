using System;
using System.Collections.Generic;
using System.Linq;
using RestSharp;
using SeatsioDotNet.Idempotency;

namespace SeatsioDotNet;

public class SeatsioException : Exception
{
    public readonly List<SeatsioApiError> Errors;
    public readonly string RequestId;

    private bool _safeToRetryWithSameKey;
    private IdempotencyKeyWindow _window;

    protected SeatsioException(List<SeatsioApiError> errors, string requestId) : base(
        ExceptionMessage(errors))
    {
        Errors = errors;
        RequestId = requestId;
    }

    protected SeatsioException(string message, Exception innerException) : base(message, innerException)
    {
    }

    private protected SeatsioException(string message, List<SeatsioApiError> errors, string requestId) : base(message)
    {
        Errors = errors;
        RequestId = requestId;
    }

    public Guid? IdempotencyKey { get; private set; }

    public bool? IdempotencyKeyHonored { get; private set; }

    public bool Replayed { get; private set; }

    public bool OutcomeIsUnknown { get; private set; }

    public bool IsSafeToRetryWithSameKey => _safeToRetryWithSameKey && (_window == null || _window.IsOpen);

    public IdempotencyKeyWindow IdempotencyKeyWindow => OutcomeIsUnknown ? _window : null;

    internal bool WindowBoundsTheKey { private get; set; }

    // How many ignored statuses the client had seen when this exception was thrown. A client derived from it
    // refuses to send once it has seen more.
    internal long IgnoredCountWhenThrown { get; set; }

    // The window a client derived with WithIdempotencyKey(exception) inherits. It can be set when the outcome is
    // known: an earlier write with the same chosen key may still bound the key.
    internal IdempotencyKeyWindow WindowToInherit => OutcomeIsUnknown || WindowBoundsTheKey ? _window : null;

    private static string ExceptionMessage(List<SeatsioApiError> errors)
    {
        return String.Join(", ", errors.Select(x => x.Message)) + ".";
    }

    private static string ExceptionMessage(RestResponse response)
    {
        var request = response.Request;
        return request?.Method + " " + response.ResponseUri + " resulted in a " + (int) response.StatusCode + " " + response.StatusDescription + " response. Body: " + response.Content;
    }

    public static SeatsioException From(RestResponse response)
    {
        return From(response, null, false, false, null);
    }

    internal static SeatsioException From(RestResponse response, Guid? idempotencyKey, bool routeHonorsKeys,
        bool mayHaveRun, IdempotencyKeyWindow window)
    {
        var parsed = ResponseInspection.ParseOrNull(response);
        var statusCode = (int) response.StatusCode;
        var errors = parsed?.Errors;
        var requestId = parsed?.RequestId;
        var message = errors != null ? ExceptionMessage(errors) : ExceptionMessage(response);

        SeatsioException exception;
        if (statusCode == 429)
        {
            exception = new RateLimitExceededException(message, errors, requestId);
        }
        else if (errors != null && errors.Any(e => e.Code == "BEST_AVAILABLE_OBJECTS_NOT_FOUND"))
        {
            exception = new BestAvailableObjectsNotFoundException(message, errors, requestId);
        }
        else
        {
            exception = new SeatsioException(message, errors, requestId);
        }

        var status = ResponseInspection.Status(response);
        var replayed = status == IdempotencyKeyStatus.Replayed;
        var outcomeIsUnknown = statusCode >= 500 || ResponseInspection.IsKeyInUse(response) ||
                               (mayHaveRun && status is not (IdempotencyKeyStatus.Replayed or IdempotencyKeyStatus.Executed or IdempotencyKeyStatus.Reused));
        var keyHonored = status != null ? status.Value.IsHonored() : routeHonorsKeys;
        var rejectedBeforeRunning = statusCode == 429 && !outcomeIsUnknown;

        exception.IdempotencyKey = idempotencyKey;
        exception.IdempotencyKeyHonored = status?.IsHonored();
        exception.Replayed = replayed;
        exception.OutcomeIsUnknown = outcomeIsUnknown;
        exception._safeToRetryWithSameKey = idempotencyKey != null && !replayed &&
                                            (rejectedBeforeRunning || (outcomeIsUnknown && keyHonored));
        exception._window = window;
        return exception;
    }

    internal static SeatsioException FromConnectionFailure(string description, Exception cause, bool isTimeout,
        bool neverSent, Guid? idempotencyKey, bool routeHonorsKeys, bool mayHaveRun, IdempotencyKeyWindow window)
    {
        SeatsioException exception = isTimeout
            ? new SeatsioTimeoutException(cause)
            : new SeatsioException("Error while executing " + description, cause);

        var isWrite = idempotencyKey != null;
        exception.IdempotencyKey = idempotencyKey;
        exception.OutcomeIsUnknown = isWrite ? mayHaveRun : !neverSent;
        exception._safeToRetryWithSameKey = isWrite && (!mayHaveRun || routeHonorsKeys);
        exception._window = window;
        return exception;
    }

    internal static SeatsioException FromRedirectedWrite(string description, Uri redirectedTo, Guid? idempotencyKey,
        IdempotencyKeyWindow window)
    {
        var exception = new SeatsioException(description + " was redirected to " + redirectedTo +
                                             ". Writes must not follow redirects: create the HttpClient with a handler that has AllowAutoRedirect = false.",
            (Exception) null);
        exception.IdempotencyKey = idempotencyKey;
        exception.OutcomeIsUnknown = true;
        exception._window = window;
        return exception;
    }

    internal static SeatsioException FromClosedWindow(Guid? idempotencyKey, IdempotencyKeyWindow window)
    {
        var exception = new SeatsioException(
            "The idempotency key window of the original request has closed: the server may have forgotten the key, so retrying with it could execute the request twice.",
            (Exception) null);
        exception.IdempotencyKey = idempotencyKey;
        exception.OutcomeIsUnknown = true;
        exception._window = window;
        return exception;
    }

    internal static SeatsioException FromUntrustedKey(Guid? idempotencyKey, IdempotencyKeyWindow window)
    {
        var exception = new SeatsioException(
            "The server has since answered that it ignores idempotency keys, so retrying with key " + idempotencyKey + " could execute the request twice.",
            (Exception) null);
        exception.IdempotencyKey = idempotencyKey;
        exception.OutcomeIsUnknown = true;
        exception._window = window;
        return exception;
    }

    public struct SeatsioExceptionTo
    {
        public List<SeatsioApiError> Errors { get; set; }
        public string RequestId { get; set; }
    }
}
