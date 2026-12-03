using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Xunit;

namespace SeatsioDotNet.Test.Idempotency;

public class ConcurrencyTest : IdempotencyTestBase
{
    [Fact]
    public async Task ConcurrentWritesOnOneClientUseTheirOwnKeys()
    {
        Handler.Always(r => FakeHandler.Json(HttpStatusCode.OK, "{}"));

        await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(() => Write())));

        Assert.Equal(50, Handler.Requests.Select(r => r.IdempotencyKey).Distinct().Count());
    }
}
