using System;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;

namespace SeatsioDotNet.Util;

// Sorts out why a request got no response. A request that was never sent can't have reached the server. Any other
// I/O failure is a lost response: the server may or may not have handled the request.
internal static class ConnectionFailures
{
    public static bool NeverSent(Exception failure)
    {
        return FailedToConnect(failure) || TimedOutConnecting(failure) || RejectedBeforeSending(failure);
    }

    // Never sent or lost response. A request that HttpClient refuses to send (such as one with an unsupported URL
    // scheme) is not retryable: it fails the same way every time.
    public static bool IsRetryable(Exception failure)
    {
        if (RejectedBeforeSending(failure))
        {
            return false;
        }

        if (NeverSent(failure))
        {
            return true;
        }

        for (var e = failure; e != null; e = e.InnerException)
        {
            if (e is HttpRequestException or IOException or SocketException or TimeoutException or OperationCanceledException)
            {
                return true;
            }
        }

        return false;
    }

    private static bool RejectedBeforeSending(Exception failure)
    {
        return failure is NotSupportedException or UriFormatException or ArgumentException;
    }

    private static bool FailedToConnect(Exception failure)
    {
        for (var e = failure; e != null; e = e.InnerException)
        {
            if (e is HttpRequestException httpRequestException)
            {
                return httpRequestException.HttpRequestError is HttpRequestError.NameResolutionError
                    or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError;
            }
        }

        return false;
    }

    // SocketsHttpHandler's ConnectTimeout. HttpClient.Timeout gives a TimeoutException too, but with the
    // cancellation that it caused as its inner exception.
    private static bool TimedOutConnecting(Exception failure)
    {
        return failure is OperationCanceledException { InnerException: TimeoutException { InnerException: null } };
    }
}
