using System.Net;
using System.Threading.Tasks;
using Xunit;

namespace SeatsioDotNet.Test.Idempotency;

public class RouteKeyTest : IdempotencyTestBase
{
    [Fact]
    public async Task TrustIsLearnedPerConcretePathNotPerPathTemplate()
    {
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("executed"));
        await Client.Charts.UpdateAsync("abc", "name");

        Handler.ThenThrow(FakeHandler.ConnectionReset).Then(HttpStatusCode.OK);
        await Client.Charts.UpdateAsync("abc", "name");
        Assert.Equal(3, Handler.Count);

        Handler.ThenThrow(FakeHandler.ConnectionReset);
        var e = await Assert.ThrowsAnyAsync<SeatsioException>(() => Client.Charts.UpdateAsync("def", "name"));
        Assert.Equal(4, Handler.Count);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task OtherRoutesAreNotTrusted()
    {
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("executed"));
        await Client.Events.CreateAsync("chartKey");
        Handler.ThenThrow(FakeHandler.ConnectionReset);

        await Assert.ThrowsAnyAsync<SeatsioException>(() => Write());

        Assert.Equal(2, Handler.Count);
    }
}
