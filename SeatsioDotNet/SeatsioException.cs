using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using RestSharp;
using SeatsioDotNet.Util;

namespace SeatsioDotNet;

public class SeatsioException : Exception
{
    public readonly List<SeatsioApiError> Errors;
    public readonly string RequestId;

    /// <summary>
    /// The <c>Idempotency-Key</c> sent with a write (any request other than <c>GET</c>, <c>HEAD</c> or
    /// <c>OPTIONS</c>), or <c>null</c> for other requests.
    /// </summary>
    public Guid? IdempotencyKey { get; internal set; }

    /// <summary>
    /// <c>true</c> when this is a write that may or may not have been executed: an attempt's response was lost, or
    /// was a <c>5xx</c>, a redirect or <c>IDEMPOTENCY_KEY_IN_USE</c>, and no later attempt got a definite answer.
    /// Retrying it by hand with <c>client.WithIdempotencyKey(e.IdempotencyKey.Value)</c> is safe.
    /// </summary>
    public bool OutcomeIsUnknown { get; internal set; }

    protected SeatsioException(List<SeatsioApiError> errors, string requestId) : base(
        ExceptionMessage(errors))
    {
        Errors = errors;
        RequestId = requestId;
    }

    protected SeatsioException(string message, List<SeatsioApiError> errors, string requestId) : base(message)
    {
        Errors = errors;
        RequestId = requestId;
    }

    protected SeatsioException(string message, Exception innerException) : base(message, innerException)
    {
    }

    private static string ExceptionMessage(List<SeatsioApiError> errors)
    {
        return String.Join(", ", errors.Select(x => x.Message)) + ".";
    }

    private static string ExceptionMessage(RestResponse response)
    {
        var request = response.Request;
        return request.Method + " " + response.ResponseUri + " resulted in a " + (int) response.StatusCode + " " + response.StatusDescription + " response. Body: " + response.Content;
    }

    public static SeatsioException From(RestResponse response)
    {
        var rateLimited = (int) response.StatusCode == 429;
        var errorResponse = ErrorResponse.ParseIfAny(response);
        if (errorResponse is not { HasErrorCode: true })
        {
            var message = ExceptionMessage(response);
            return rateLimited
                ? new RateLimitExceededException(message, errorResponse?.Errors, errorResponse?.RequestId)
                : new SeatsioException(message, errorResponse?.Errors, errorResponse?.RequestId);
        }

        if (rateLimited)
        {
            return new RateLimitExceededException(errorResponse.Errors, errorResponse.RequestId);
        }

        if (errorResponse.Errors.Any(e => e.Code == "BEST_AVAILABLE_OBJECTS_NOT_FOUND"))
        {
            return new BestAvailableObjectsNotFoundException(errorResponse.Errors, errorResponse.RequestId);
        }

        return new SeatsioException(errorResponse.Errors, errorResponse.RequestId);
    }

    // outcomeIsUnknown: whether a write may or may not have run; ignored for requests without an idempotency key
    internal static SeatsioException From(RestResponse response, Guid? idempotencyKey, bool outcomeIsUnknown)
    {
        return WithKey(From(response), idempotencyKey, outcomeIsUnknown);
    }

    // No response arrived: the request was never sent, or the response was lost.
    internal static SeatsioException FromConnectionFailure(string request, Exception failure, Guid? idempotencyKey, bool outcomeIsUnknown)
    {
        var exception = failure is OperationCanceledException or TimeoutException
            ? new SeatsioTimeoutException(failure)
            : new SeatsioException("Error while executing " + request, failure);
        return WithKey(exception, idempotencyKey, outcomeIsUnknown);
    }

    internal static SeatsioException FromRedirectedWrite(string request, Uri redirectedTo, Guid idempotencyKey)
    {
        var exception = new SeatsioException(request + " was redirected to " + redirectedTo + ". Writes must not follow redirects: " +
                                             "use an HttpClient whose handler has AllowAutoRedirect = false.", (Exception) null);
        return WithKey(exception, idempotencyKey, true);
    }

    private static SeatsioException WithKey(SeatsioException exception, Guid? idempotencyKey, bool outcomeIsUnknown)
    {
        exception.IdempotencyKey = idempotencyKey;
        exception.OutcomeIsUnknown = idempotencyKey != null && outcomeIsUnknown;
        return exception;
    }

    public struct SeatsioExceptionTo
    {
        public List<SeatsioApiError> Errors { get; set; }
        public string RequestId { get; set; }
    }
}
