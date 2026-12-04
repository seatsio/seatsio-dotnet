using System.Threading;

namespace SeatsioDotNet.Idempotency;

internal sealed class KeyHistory
{
    private IdempotencyKeyWindow _windowOfFirstSentWrite;

    public KeyHistory(IdempotencyKeyWindow windowOfFirstSentWrite)
    {
        _windowOfFirstSentWrite = windowOfFirstSentWrite;
    }

    public IdempotencyKeyWindow WindowOfFirstSentWrite => Volatile.Read(ref _windowOfFirstSentWrite);

    public void WriteMayHaveReachedServer(IdempotencyKeyWindow window)
    {
        Interlocked.CompareExchange(ref _windowOfFirstSentWrite, window, null);
    }
}
