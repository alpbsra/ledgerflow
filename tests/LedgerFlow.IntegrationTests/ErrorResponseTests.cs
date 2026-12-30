using System.Net;
using System.Net.Http.Json;

namespace LedgerFlow.IntegrationTests;

[Collection("api")]
public sealed class ErrorResponseTests(LedgerFlowFactory factory)
{
    private readonly HttpClient _client = factory.CreateDefaultClient(new IdempotencyKeyHandler());

    [Theory]
    [InlineData("/payments/00000000-0000-0000-0000-000000000000")]
    [InlineData("/orders/00000000-0000-0000-0000-000000000000")]
    [InlineData("/no-such-route")]
    public async Task NotFoundReturnsProblemDetailsWithTraceId(string url)
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await _client.GetAsync(url, ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await ProblemDetailsAssert.IsProblemDetailsAsync(response, 404, ct);
    }

    [Fact]
    public async Task WrongHttpMethodReturnsProblemDetails()
    {
        var ct = TestContext.Current.CancellationToken;

        // /payments/{id} exists for GET only.
        var response = await _client.DeleteAsync($"/payments/{Guid.NewGuid()}", ct);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        await ProblemDetailsAssert.IsProblemDetailsAsync(response, 405, ct);
    }

    [Fact]
    public async Task ValidationErrorReturnsProblemDetailsWithTraceIdAndErrors()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await _client.PostAsJsonAsync(
            "/payments", new { orderId = Guid.Empty, amount = 10m, currency = "EUR" }, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await ProblemDetailsAssert.IsProblemDetailsAsync(response, 400, ct);
        Assert.True(body.GetProperty("errors").TryGetProperty("OrderId", out _));
    }
}
