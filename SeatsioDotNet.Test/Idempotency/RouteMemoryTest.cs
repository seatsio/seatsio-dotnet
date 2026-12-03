using SeatsioDotNet.Idempotency;
using Xunit;

namespace SeatsioDotNet.Test.Idempotency;

public class RouteMemoryTest
{
    private readonly IdempotencyState _state = new(5, new FakeClock());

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
        for (var i = 0; i < IdempotencyState.MaxRememberedRoutes; i++)
        {
            _state.Remember("POST /" + i, IdempotencyKeyStatus.Executed, 0);
        }

        Assert.True(_state.HonorsKeys("POST /0"));
        _state.Remember("POST /new", IdempotencyKeyStatus.Executed, 0);

        Assert.Equal(IdempotencyState.MaxRememberedRoutes, _state.RememberedRouteCount);
        Assert.True(_state.HonorsKeys("POST /0"));
        Assert.False(_state.HonorsKeys("POST /1"));
        Assert.True(_state.HonorsKeys("POST /new"));
    }

    [Theory]
    [InlineData(" Executed ", IdempotencyKeyStatus.Executed)]
    [InlineData("IN-USE", IdempotencyKeyStatus.InUse)]
    [InlineData("something", null)]
    [InlineData(null, null)]
    public void ParsesStatuses(string value, IdempotencyKeyStatus? expected)
    {
        Assert.Equal(expected, IdempotencyKeyStatusParser.Parse(value));
    }
}
