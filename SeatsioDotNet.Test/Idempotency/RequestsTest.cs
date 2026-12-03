using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Xunit;

namespace SeatsioDotNet.Test.Idempotency;

public class RequestsTest : IdempotencyTestBase
{
    [Fact]
    public async Task ReadsSendNoKey()
    {
        await Read();

        Assert.Null(Handler.Requests.Single().IdempotencyKey);
    }

    [Fact]
    public async Task WritesSendARandomKeyAndTheDefaultHeaders()
    {
        await Write();

        var request = Handler.Requests.Single();
        var key = Guid.Parse(request.IdempotencyKey);
        Assert.Equal('4', key.ToString()[14]);
        Assert.Equal("workspace-key", request.WorkspaceKey);
        Assert.Equal(".NET", request.ClientLib);
    }

    [Fact]
    public async Task EveryRetryOfACallSendsTheSameKeyAndTheNextCallANewOne()
    {
        Handler.Then(HttpStatusCode.TooManyRequests).Then(HttpStatusCode.TooManyRequests).Then(HttpStatusCode.OK);

        await Write();
        await Write();

        var keys = Handler.Requests.Select(r => r.IdempotencyKey).ToList();
        Assert.Equal(4, keys.Count);
        Assert.Single(keys.Take(3).Distinct());
        Assert.NotEqual(keys[0], keys[3]);
    }

    [Fact]
    public async Task AnExplicitKeyIsSentWithEveryWriteOfTheDerivedClientOnly()
    {
        var key = Guid.NewGuid();
        var derived = Client.WithIdempotencyKey(key);

        await Write(derived);
        await Write(derived);
        await Read(derived);
        await Write();

        Assert.Equal(key.ToString(), Handler.Requests[0].IdempotencyKey);
        Assert.Equal(key.ToString(), Handler.Requests[1].IdempotencyKey);
        Assert.Null(Handler.Requests[2].IdempotencyKey);
        Assert.NotEqual(key.ToString(), Handler.Requests[3].IdempotencyKey);
        Assert.Equal("workspace-key", Handler.Requests[0].WorkspaceKey);
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("6ba7b810-9dad-11d1-80b4-00c04fd430c8")] // version 1
    [InlineData("a3bb189e-8bf9-3888-9912-ace4e6543002")] // version 3
    [InlineData("1b4e28ba-2fa1-4d2b-c83f-b4c0de1f2a10")] // version 4, wrong variant
    public void InvalidKeysAreRejected(string key)
    {
        Assert.Throws<ArgumentException>(() => Client.WithIdempotencyKey(Guid.Parse(key)));
    }

    [Fact]
    public async Task WritesDoNotFollowRedirectsAndTreatThemAsMaybeExecuted()
    {
        Handler.Then(HttpStatusCode.Found, null, r => r.Headers.Location = new Uri(BaseUrl + "/elsewhere"));

        var e = await Fails(() => Write());

        Assert.Single(Handler.Requests);
        Assert.True(e.OutcomeIsUnknown);
        Assert.False(e.IsSafeToRetryWithSameKey);
    }

    [Fact]
    public async Task ReadsFollowRedirects()
    {
        Handler.Then(HttpStatusCode.Found, null, r => r.Headers.Location = new Uri(BaseUrl + "/elsewhere"))
            .Then(HttpStatusCode.OK);

        await Read();

        Assert.Equal("/elsewhere", Handler.Requests[1].Uri.AbsolutePath);
    }
}
