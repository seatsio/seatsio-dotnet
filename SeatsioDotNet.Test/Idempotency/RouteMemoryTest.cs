using SeatsioDotNet.Idempotency;
using Xunit;

namespace SeatsioDotNet.Test.Idempotency;

public class RouteMemoryTest
{
    private readonly SharedIdempotencyState _state = new(5, new FakeClock());

    [Fact]
    public void UnknownRoutesDoNotHonorKeys()
    {
        Assert.False(_state.HonorsKeys("POST /charts"));
    }

    [Fact]
    public void LearnsFromAnyKnownStatusAndIgnoresMissingOnes()
    {
        _state.Remember("POST /a", IdempotencyKeyStatus.Reused, 0);
        _state.Remember("POST /b", null, 0);

        Assert.True(_state.HonorsKeys("POST /a"));
        Assert.False(_state.HonorsKeys("POST /b"));
    }

    [Fact]
    public void AnIgnoredStatusClearsEveryRoute()
    {
        _state.Remember("POST /a", IdempotencyKeyStatus.Executed, 0);
        _state.Remember("POST /b", IdempotencyKeyStatus.Ignored, 0);

        Assert.False(_state.HonorsKeys("POST /a"));
        Assert.False(_state.HonorsKeys("POST /b"));
        Assert.Equal(1, _state.IgnoredCount);
    }

    [Fact]
    public void AnHonoredAnswerDoesNotRestoreTrustWhenAnIgnoredLandedDuringTheCall()
    {
        var atStart = _state.IgnoredCount;
        _state.Remember("POST /b", IdempotencyKeyStatus.Ignored, atStart);
        _state.Remember("POST /a", IdempotencyKeyStatus.Executed, atStart);

        Assert.False(_state.HonorsKeys("POST /a"));
    }

    [Fact]
    public void EvictsTheLeastRecentlyUsedRoute()
    {
        for (var i = 0; i < SharedIdempotencyState.MaxRememberedRoutes; i++)
        {
            _state.Remember("POST /" + i, IdempotencyKeyStatus.Executed, 0);
        }

        Assert.True(_state.HonorsKeys("POST /0"));
        _state.Remember("POST /new", IdempotencyKeyStatus.Executed, 0);

        Assert.Equal(SharedIdempotencyState.MaxRememberedRoutes, _state.RememberedRouteCount);
        Assert.True(_state.HonorsKeys("POST /0"));
        Assert.False(_state.HonorsKeys("POST /1"));
        Assert.True(_state.HonorsKeys("POST /new"));
    }

    [Theory]
    [InlineData(" Executed ", "Executed")]
    [InlineData("IN-USE", "InUse")]
    [InlineData("something", null)]
    [InlineData(null, null)]
    public void ParsesStatuses(string value, string expected)
    {
        Assert.Equal(expected, IdempotencyKeyStatusParser.Parse(value)?.ToString());
    }
}
