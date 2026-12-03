using System.Linq;
using System.Net;
using System.Threading.Tasks;
using SeatsioDotNet.Idempotency;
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

    [Fact]
    public async Task ConcurrentAnswersOnManyRoutesKeepTheRouteMemoryWithinItsLimit()
    {
        Handler.Always(_ => Answer("executed"));

        await UpdateChartsConcurrently(SharedIdempotencyState.MaxRememberedRoutes + 100);

        Assert.Equal(SharedIdempotencyState.MaxRememberedRoutes, Client.SharedIdempotencyState.RememberedRouteCount);
        Assert.Equal(0, Client.SharedIdempotencyState.IgnoredCount);
    }

    [Fact]
    public async Task ConcurrentIgnoredAnswersAreAllCounted()
    {
        Handler.Always(r => Answer(r.RequestUri!.AbsolutePath.EndsWith("0") ? "ignored" : "executed"));

        await UpdateChartsConcurrently(100);

        Assert.Equal(10, Client.SharedIdempotencyState.IgnoredCount);
    }

    private Task UpdateChartsConcurrently(int count)
    {
        return Task.WhenAll(Enumerable.Range(0, count).Select(i => Task.Run(() => Client.Charts.UpdateAsync("chart-" + i, "name"))));
    }

    private static System.Net.Http.HttpResponseMessage Answer(string status)
    {
        var response = FakeHandler.Json(HttpStatusCode.OK, "{}");
        FakeHandler.Status(status)(response);
        return response;
    }
}
