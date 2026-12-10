using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using RestSharp.Interceptors;

namespace SeatsioDotNet.Util;

// Gives every write a body, empty if it has none. SocketsHttpHandler resends a request without a body by itself when
// a reused connection closes before the answer arrives, even if the server received it. It never resends a request
// with a body.
internal sealed class WriteContent : Interceptor
{
    public static readonly WriteContent Instance = new();

    public override ValueTask BeforeHttpRequest(HttpRequestMessage requestMessage, CancellationToken cancellationToken)
    {
        requestMessage.Content ??= new ByteArrayContent(Array.Empty<byte>());
        return ValueTask.CompletedTask;
    }
}
