using System.Net;
using System.Threading.Tasks;
using RestSharp;
using SeatsioDotNet.Idempotency;
using Xunit;

namespace SeatsioDotNet.Test.Idempotency;

public class ErrorResponseTest : IdempotencyTestBase
{
    private async Task<SeatsioException> ReadFailsWith(HttpStatusCode status, string body, string contentType)
    {
        Client.SetMaxRetries(0);
        Handler.Then(_ => new HttpResponseMessageBuilder(status, body, contentType).Build());
        return await Assert.ThrowsAnyAsync<SeatsioException>(() => Read());
    }

    [Fact]
    public async Task ListingCategoriesThrowsOnAnErrorResponse()
    {
        Handler.Then(HttpStatusCode.NotFound, FakeHandler.Errors("CHART_NOT_FOUND"));

        var e = await Assert.ThrowsAsync<SeatsioException>(() => Client.Charts.ListCategoriesAsync("unknownChart"));

        Assert.Equal("CHART_NOT_FOUND", e.Errors[0].Code);
    }

    [Fact]
    public void TheErrorBodyOfAResponseIsParsedOnce()
    {
        var response = new RestResponse(new RestRequest())
        {
            StatusCode = HttpStatusCode.Conflict,
            ContentType = "application/json",
            Content = FakeHandler.Errors(ResponseInspection.KeyInUse)
        };

        Assert.Same(ResponseInspection.ParseOrNull(response), ResponseInspection.ParseOrNull(response));
        Assert.True(ResponseInspection.IsKeyInUse(response));
    }

    [Fact]
    public async Task JoinsTheErrorMessages()
    {
        var e = await ReadFailsWith(HttpStatusCode.BadRequest, FakeHandler.Errors("A", "B"), "application/json; charset=utf-8");

        Assert.Equal("A message, B message.", e.Message);
        Assert.Equal(2, e.Errors.Count);
        Assert.Equal("req-1", e.RequestId);
    }

    [Theory]
    [InlineData("{\"errors\":[]}", "application/json")]
    [InlineData("null", "application/json")]
    [InlineData("{not json", "application/json")]
    [InlineData("{\"errors\":[{\"code\":\"A\",\"message\":\"a\"}]}", "text/plain")]
    [InlineData("{\"errors\":[{\"code\":\"A\",\"message\":\"a\"}]}", null)]
    public async Task FallsBackToTheRawBody(string body, string contentType)
    {
        var e = await ReadFailsWith(HttpStatusCode.BadRequest, body, contentType);

        Assert.Equal("Get " + BaseUrl + "/charts/chartKey resulted in a 400 Bad Request response. Body: " + body, e.Message);
        Assert.Null(e.Errors);
    }

    [Fact]
    public async Task KeepsTheRequestIdWhenThereAreNoErrors()
    {
        var e = await ReadFailsWith(HttpStatusCode.BadRequest, "{\"errors\":null,\"requestId\":\"r\"}", "application/json");

        Assert.Null(e.Errors);
        Assert.Equal("r", e.RequestId);
    }

    [Fact]
    public async Task DropsNullErrors()
    {
        var e = await ReadFailsWith(HttpStatusCode.BadRequest, "{\"errors\":[null,{\"code\":\"A\",\"message\":\"a\"}]}", "application/json");

        Assert.Equal("A", Assert.Single(e.Errors).Code);
    }

    [Fact]
    public async Task A429WithoutErrorsIsStillARateLimitException()
    {
        var e = await ReadFailsWith(HttpStatusCode.TooManyRequests, "slow down", "text/plain");

        Assert.IsType<RateLimitExceededException>(e);
        Assert.Null(e.Errors);
    }

    [Fact]
    public async Task BestAvailableNotFoundHasItsOwnException()
    {
        var e = await ReadFailsWith(HttpStatusCode.BadRequest, FakeHandler.Errors("X", "BEST_AVAILABLE_OBJECTS_NOT_FOUND"), "application/json");

        Assert.IsType<BestAvailableObjectsNotFoundException>(e);
    }
}
