using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using RestSharp.Interceptors;

namespace SeatsioDotNet.Util;

internal sealed class WriteContent : Interceptor
{
    public static readonly WriteContent Instance = new();

    public override ValueTask BeforeHttpRequest(HttpRequestMessage requestMessage, CancellationToken cancellationToken)
    {
        requestMessage.Content ??= new ByteArrayContent(Array.Empty<byte>());
        return ValueTask.CompletedTask;
    }
}
