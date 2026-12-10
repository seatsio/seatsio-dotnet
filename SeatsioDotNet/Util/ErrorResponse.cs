using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using RestSharp;

namespace SeatsioDotNet.Util;

// The body of an error response, if it is a JSON object.
internal sealed class ErrorResponse
{
    private const string IdempotencyKeyInUse = "IDEMPOTENCY_KEY_IN_USE";

    public List<SeatsioApiError> Errors { get; private init; }
    public string RequestId { get; private init; }

    public bool HasErrorCode => Errors is { Count: > 0 };

    public static ErrorResponse ParseIfAny(RestResponse response)
    {
        if (response.ContentType == null || !response.ContentType.Contains("application/json") || response.Content == null)
        {
            return null;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<SeatsioException.SeatsioExceptionTo?>(response.Content,
                SeatsioRestClient.SeatsioJsonSerializerOptions());
            return parsed == null
                ? null
                : new ErrorResponse
                {
                    Errors = parsed.Value.Errors?.Where(e => e != null).ToList(),
                    RequestId = parsed.Value.RequestId
                };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static bool IsIdempotencyKeyInUse(RestResponse response)
    {
        if ((int) response.StatusCode != 409)
        {
            return false;
        }

        var errorResponse = ParseIfAny(response);
        return errorResponse is { HasErrorCode: true } && errorResponse.Errors.Any(e => e.Code == IdempotencyKeyInUse);
    }
}
