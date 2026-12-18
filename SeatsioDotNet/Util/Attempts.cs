using System;
using System.Linq;
using RestSharp;

namespace SeatsioDotNet.Util;

internal static class Attempts
{
    private const string IdempotencyKeyStatusHeader = "Idempotency-Key-Status";

    public static bool OutcomeIsUnknownAfter(Exception failure, bool outcomeWasUnknown)
    {
        return outcomeWasUnknown || !ConnectionFailures.NeverSent(failure);
    }

    public static bool OutcomeIsUnknownAfter(RestResponse response, bool outcomeWasUnknown)
    {
        var status = (int) response.StatusCode;
        if (status == 429 || AnsweredBeforeTheKeyWasChecked(status))
        {
            return outcomeWasUnknown;
        }

        var unknown = status >= 500 || status < 400 || ErrorResponse.IsIdempotencyKeyInUse(response);
        return unknown || (outcomeWasUnknown && !KeyWasHandled(response));
    }

    public static bool IsRetryable(Exception failure, bool isWrite)
    {
        return ConnectionFailures.IsRetryable(failure) &&
               (isWrite ? ConnectionFailures.NeverSent(failure) : !ConnectionFailures.ClientGaveUpWaiting(failure));
    }

    public static bool IsRetryable(RestResponse response, bool isWrite)
    {
        if (ServerAskedToRetryLater(response))
        {
            return true;
        }

        if ((int) response.StatusCode < 500)
        {
            return false;
        }

        return !isWrite || KeyWasHonoured(response);
    }

    public static bool ServerAskedToRetryLater(RestResponse response)
    {
        return (int) response.StatusCode == 429 || ErrorResponse.IsIdempotencyKeyInUse(response);
    }

    public static bool CouldRunAWriteThatMayHaveRunAgain(RestResponse response, bool isWrite, bool outcomeIsUnknown)
    {
        return isWrite && outcomeIsUnknown && KeyWasIgnored(response);
    }

    private static bool AnsweredBeforeTheKeyWasChecked(int status)
    {
        return status is 401 or 403 or 407;
    }

    private static bool KeyWasIgnored(RestResponse response) => KeyStatusOf(response) == "ignored";

    private static bool KeyWasHonoured(RestResponse response) => KeyStatusOf(response) == "executed";

    private static bool KeyWasHandled(RestResponse response)
    {
        var status = KeyStatusOf(response);
        return !string.IsNullOrEmpty(status) && status != "ignored";
    }

    private static string KeyStatusOf(RestResponse response)
    {
        return response.Headers?
            .FirstOrDefault(h => string.Equals(h.Name, IdempotencyKeyStatusHeader, StringComparison.OrdinalIgnoreCase))?
            .Value?.ToString()?.Trim().ToLowerInvariant();
    }
}
