using System.Net.Http.Json;
using System.Text.Json;

namespace LedgerFlow.IntegrationTests;

// Checks the shape every error response must have (LF-304): ProblemDetails JSON with a traceId.
internal static class ProblemDetailsAssert
{
    public static async Task<JsonElement> IsProblemDetailsAsync(
        HttpResponseMessage response,
        int expectedStatus,
        CancellationToken cancellationToken)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        Assert.Equal(expectedStatus, body.GetProperty("status").GetInt32());

        Assert.True(body.TryGetProperty("traceId", out var traceId), "ProblemDetails body has no traceId.");
        Assert.False(string.IsNullOrWhiteSpace(traceId.GetString()));

        return body;
    }
}
