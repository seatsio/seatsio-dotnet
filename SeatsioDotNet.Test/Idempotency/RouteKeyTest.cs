using System.Net;
using System.Threading.Tasks;
using Xunit;

namespace SeatsioDotNet.Test.Idempotency;

public class RouteKeyTest : IdempotencyTestBase
{
    [Fact]
    public async Task TheRouteIsTheConcretePathWithoutTheQueryString()
    {
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("executed"));
        await Client.Events.CreateAsync("chartKey");
        Handler.ThenThrow(FakeHandler.ConnectionReset).Then(HttpStatusCode.OK);
        await Client.Events.CreateAsync("chartKey");

        Assert.Equal(3, Handler.Count);
    }

    [Fact]
    public async Task OtherRoutesAreNotTrusted()
    {
        Handler.Then(HttpStatusCode.OK, "{}", FakeHandler.Status("executed"));
        await Client.Events.CreateAsync("chartKey");
        Handler.ThenThrow(FakeHandler.ConnectionReset);

        await Fails(() => Write());

        Assert.Equal(2, Handler.Count);
    }
}
