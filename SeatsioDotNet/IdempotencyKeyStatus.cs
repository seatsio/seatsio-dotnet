namespace SeatsioDotNet;

internal enum IdempotencyKeyStatus
{
    Executed,
    Replayed,
    InUse,
    Reused,
    Ignored
}

internal static class IdempotencyKeyStatusParser
{
    public const string HeaderName = "Idempotency-Key-Status";

    public static IdempotencyKeyStatus? Parse(string value)
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            "executed" => IdempotencyKeyStatus.Executed,
            "replayed" => IdempotencyKeyStatus.Replayed,
            "in-use" => IdempotencyKeyStatus.InUse,
            "reused" => IdempotencyKeyStatus.Reused,
            "ignored" => IdempotencyKeyStatus.Ignored,
            _ => null
        };
    }

    public static bool IsHonored(this IdempotencyKeyStatus status) => status != IdempotencyKeyStatus.Ignored;
}
