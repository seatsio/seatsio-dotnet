using System;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;

namespace SeatsioDotNet.Util;

internal static class ConnectionFailures
{
    public static bool NeverSent(Exception failure)
    {
        return FailedToConnect(failure) || TimedOutConnecting(failure) || RejectedBeforeSending(failure);
    }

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

    public static bool ClientGaveUpWaiting(Exception failure)
    {
        if (TimedOutConnecting(failure))
        {
            return false;
        }

        for (var e = failure; e != null; e = e.InnerException)
        {
            if (e is OperationCanceledException or TimeoutException)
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

    private static bool TimedOutConnecting(Exception failure)
    {
        return failure is OperationCanceledException { InnerException: TimeoutException { InnerException: null } };
    }
}
