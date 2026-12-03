namespace SeatsioDotNet;

/// <summary>
/// What the server did with the <c>Idempotency-Key</c> of a write, as reported in the
/// <c>Idempotency-Key-Status</c> response header.
/// </summary>
public enum IdempotencyKeyStatus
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

    /// <returns>the status, or null when the value is missing or unknown</returns>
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
