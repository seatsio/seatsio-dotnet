using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using RestSharp;

namespace SeatsioDotNet.Idempotency;

internal static class ResponseInspection
{
    public const string KeyInUse = "IDEMPOTENCY_KEY_IN_USE";
    public static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(30);

    private static readonly ConditionalWeakTable<RestResponse, StrongBox<ParsedBody>> ParsedBodies = new();

    public sealed record ParsedBody(List<SeatsioApiError> Errors, string RequestId);

    /// <returns>the parsed error body, or null when the response is not JSON or cannot be parsed</returns>
    public static ParsedBody Parse(RestResponse response)
    {
        return ParsedBodies.GetValue(response, r => new StrongBox<ParsedBody>(ParseBody(r))).Value;
    }

    private static ParsedBody ParseBody(RestResponse response)
    {
        if (response.ContentType == null || !response.ContentType.Contains("application/json") || response.Content == null)
        {
            return null;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<SeatsioException.SeatsioExceptionTo?>(response.Content, SeatsioRestClient.SharedJsonSerializerOptions);
            if (parsed == null)
            {
                return null;
            }

            var errors = parsed.Value.Errors?.Where(e => e != null).ToList();
            return new ParsedBody(errors is { Count: > 0 } ? errors : null, parsed.Value.RequestId);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static bool IsKeyInUse(RestResponse response)
    {
        return (int) response.StatusCode == 409 && Parse(response)?.Errors?[0].Code == KeyInUse;
    }

    public static bool IsRetryable(RestResponse response)
    {
        return (int) response.StatusCode == 429 || IsKeyInUse(response);
    }

    public static IdempotencyKeyStatus? Status(RestResponse response)
    {
        return IdempotencyKeyStatusParser.Parse(Header(response, IdempotencyKeyStatusParser.HeaderName));
    }

    public static TimeSpan RetryAfter(RestResponse response)
    {
        var value = Header(response, "Retry-After");
        if (value == null || !long.TryParse(value.Trim(), out var seconds) || seconds < 0)
        {
            return TimeSpan.Zero;
        }

        return seconds >= MaxRetryAfter.TotalSeconds ? MaxRetryAfter : TimeSpan.FromSeconds(seconds);
    }

    private static string Header(RestResponse response, string name)
    {
        return response.Headers?
            .FirstOrDefault(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase))?
            .Value?.ToString();
    }
}
