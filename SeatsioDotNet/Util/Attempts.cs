using System;
using System.Linq;
using RestSharp;

namespace SeatsioDotNet.Util;

internal static class Attempts
{
    public static bool OutcomeIsUnknownAfter(Exception failure, bool outcomeWasUnknown)
    {
        return outcomeWasUnknown || !ConnectionFailures.NeverSent(failure);
    }

    public static bool OutcomeIsUnknownAfter(AttemptResponse response, bool outcomeWasUnknown)
    {
        var status = response.Status;
        if (status == 429 || AnsweredBeforeTheKeyWasChecked(status))
        {
            return outcomeWasUnknown;
        }

        var unknown = status >= 500 || status < 400 || response.KeyInUse;
        return unknown || (outcomeWasUnknown && !KeyWasHandled(response));
    }

    public static bool IsRetryable(Exception failure, bool isWrite)
    {
        return ConnectionFailures.IsRetryable(failure) &&
               (isWrite ? ConnectionFailures.NeverSent(failure) : !ConnectionFailures.ClientGaveUpWaiting(failure));
    }

    public static bool IsRetryable(AttemptResponse response, bool isWrite)
    {
        if (ServerAskedToRetryLater(response))
        {
            return true;
        }

        if (response.Status < 500)
        {
            return false;
        }

        return !isWrite || KeyWasHonoured(response);
    }

    public static bool ServerAskedToRetryLater(AttemptResponse response)
    {
        return response.Status == 429 || response.KeyInUse;
    }

    public static bool CouldRunAWriteThatMayHaveRunAgain(AttemptResponse response, bool isWrite, bool outcomeIsUnknown)
    {
        return isWrite && outcomeIsUnknown && KeyWasIgnored(response);
    }

    private static bool AnsweredBeforeTheKeyWasChecked(int status)
    {
        return status is 401 or 403 or 407;
    }

    private static bool KeyWasIgnored(AttemptResponse response) => response.KeyStatus == "ignored";

    private static bool KeyWasHonoured(AttemptResponse response) => response.KeyStatus == "executed";

    private static bool KeyWasHandled(AttemptResponse response)
    {
        return !string.IsNullOrEmpty(response.KeyStatus) && !KeyWasIgnored(response);
    }
}

internal sealed class AttemptResponse
{
    private const string IdempotencyKeyStatusHeader = "Idempotency-Key-Status";

    public AttemptResponse(RestResponse response)
    {
        Status = (int) response.StatusCode;
        KeyInUse = ErrorResponse.IsIdempotencyKeyInUse(response);
        KeyStatus = HeaderValue(response, IdempotencyKeyStatusHeader)?.Trim().ToLowerInvariant();
    }

    public int Status { get; }

    public bool KeyInUse { get; }

    public string KeyStatus { get; }

    public static string HeaderValue(RestResponse response, string name)
    {
        return response.Headers?
            .FirstOrDefault(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase))?
            .Value?.ToString();
    }
}
