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

    public Guid? IdempotencyKey { get; internal set; }

    public bool OutcomeIsUnknown { get; internal set; }

    public int? Status { get; private set; }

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
        var exception = FromErrorResponse(response);
        exception.Status = response.StatusCode == 0 ? null : (int) response.StatusCode;
        return exception;
    }

    private static SeatsioException FromErrorResponse(RestResponse response)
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

    internal static SeatsioException From(RestResponse response, Guid? idempotencyKey, bool outcomeIsUnknown)
    {
        return WithKey(From(response), idempotencyKey, outcomeIsUnknown);
    }

    internal static SeatsioException FromConnectionFailure(string request, Exception failure, Guid? idempotencyKey, bool outcomeIsUnknown)
    {
        var exception = failure is OperationCanceledException or TimeoutException
            ? new SeatsioTimeoutException(failure)
            : new SeatsioException("Error while executing " + request, failure);
        return WithKey(exception, idempotencyKey, outcomeIsUnknown);
    }

    internal static SeatsioException FromRedirectedWrite(string request, RestResponse response, Guid idempotencyKey)
    {
        var exception = new SeatsioException(request + " was redirected to " + response.ResponseUri + ". Writes must not follow redirects: " +
                                             "use an HttpClient whose handler has AllowAutoRedirect = false.", (Exception) null);
        exception.Status = (int) response.StatusCode;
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
