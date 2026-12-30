using System.Net;
using System.Net.Http.Json;
using System.Text;
using LedgerFlow.Payments.Infrastructure;
using LedgerFlow.Payments.Infrastructure.Idempotency;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LedgerFlow.IntegrationTests;

// The client here does NOT add keys automatically: every test sets (or omits) the header itself.
[Collection("api")]
public sealed class IdempotencyApiTests(LedgerFlowFactory factory)
{
    private const string HeaderName = "Idempotency-Key";
    private const string ReplayedHeaderName = "Idempotent-Replayed";

    private readonly HttpClient _client = factory.CreateClient();

    private sealed record PaymentDto(Guid Id, string Status, string? ProviderReference);

    [Fact]
    public async Task RetryWithTheSameKeyReplaysTheCreatedPaymentAndCreatesNothingNew()
    {
        var ct = TestContext.Current.CancellationToken;
        var key = NewKey();
        var orderId = Guid.NewGuid();
        var body = CreatePaymentJson(orderId, 25.00m);

        var first = await PostAsync("/payments", body, key, ct);
        var retry = await PostAsync("/payments", body, key, ct);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.False(first.Headers.Contains(ReplayedHeaderName));
        Assert.Equal("true", Assert.Single(retry.Headers.GetValues(ReplayedHeaderName)));
        Assert.Equal(first.Headers.Location, retry.Headers.Location);
        Assert.Equal("application/json", retry.Content.Headers.ContentType?.MediaType);

        var created = await first.Content.ReadFromJsonAsync<PaymentDto>(ct);
        var replayed = await retry.Content.ReadFromJsonAsync<PaymentDto>(ct);
        Assert.Equal(created, replayed);

        Assert.Equal(1, await CountPaymentsForOrderAsync(orderId, ct));
    }

    [Fact]
    public async Task RetriedCaptureReplaysTheSuccessWhileANewCaptureIsNotAllowed()
    {
        var ct = TestContext.Current.CancellationToken;
        var payment = await CreateAuthorizedPaymentAsync(ct);
        var captureUrl = $"/payments/{payment.Id}/capture";
        var key = NewKey();

        var first = await PostAsync(captureUrl, body: null, key, ct);
        var retry = await PostAsync(captureUrl, body: null, key, ct);
        var otherRequest = await PostAsync(captureUrl, body: null, NewKey(), ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.True(retry.Headers.Contains(ReplayedHeaderName));
        Assert.Equal("Captured", (await retry.Content.ReadFromJsonAsync<PaymentDto>(ct))?.Status);

        // A different request (new key) still gets the honest answer.
        Assert.Equal(HttpStatusCode.Conflict, otherRequest.StatusCode);
    }

    [Fact]
    public async Task SameKeyWithADifferentBodyIsRejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var key = NewKey();
        var orderId = Guid.NewGuid();

        var first = await PostAsync("/payments", CreatePaymentJson(orderId, 25.00m), key, ct);
        var different = await PostAsync("/payments", CreatePaymentJson(orderId, 99.00m), key, ct);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, different.StatusCode);
        await ProblemDetailsAssert.IsProblemDetailsAsync(different, 422, ct);
        Assert.Equal(1, await CountPaymentsForOrderAsync(orderId, ct));
    }

    [Fact]
    public async Task MissingKeyIsRejectedAndNothingIsCreated()
    {
        var ct = TestContext.Current.CancellationToken;
        var orderId = Guid.NewGuid();

        var response = await PostAsync("/payments", CreatePaymentJson(orderId, 25.00m), key: null, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await ProblemDetailsAssert.IsProblemDetailsAsync(response, 400, ct);
        Assert.Equal(0, await CountPaymentsForOrderAsync(orderId, ct));
    }

    [Fact]
    public async Task ValidationErrorReleasesTheKeySoItCanBeUsedAgain()
    {
        var ct = TestContext.Current.CancellationToken;
        var key = NewKey();
        var orderId = Guid.NewGuid();

        var invalid = await PostAsync("/payments", CreatePaymentJson(orderId, -1m), key, ct);
        var corrected = await PostAsync("/payments", CreatePaymentJson(orderId, 25.00m), key, ct);

        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.Created, corrected.StatusCode);
        Assert.False(corrected.Headers.Contains(ReplayedHeaderName));
    }

    [Fact]
    public async Task DuplicateWhileTheFirstRequestIsStillRunningGetsConflict()
    {
        var ct = TestContext.Current.CancellationToken;
        var key = NewKey();
        var orderId = Guid.NewGuid();
        var body = CreatePaymentJson(orderId, 25.00m);

        // Simulate a first request that reserved the key and is still running (or crashed).
        var fingerprint = IdempotencyFingerprint.Compute("POST", "/payments", Encoding.UTF8.GetBytes(body));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<IdempotencyStore>();
            var reservation = await store.ReserveAsync(key, fingerprint, ct);
            Assert.Equal(ReservationOutcome.Reserved, reservation.Outcome);
        }

        var duplicate = await PostAsync("/payments", body, key, ct);

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        await ProblemDetailsAssert.IsProblemDetailsAsync(duplicate, 409, ct);
        Assert.Equal(0, await CountPaymentsForOrderAsync(orderId, ct));
    }

    [Fact]
    public async Task ExpiredKeyCanBeUsedForANewRequest()
    {
        var ct = TestContext.Current.CancellationToken;
        var key = NewKey();

        // A key first used 25 hours ago, for a different request.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            var old = IdempotencyRecord.Reserve(key, new string('A', IdempotencyRecord.FingerprintLength), DateTimeOffset.UtcNow.AddHours(-25));
            old.Complete(201, "{}", "application/json", location: null, DateTimeOffset.UtcNow.AddHours(-25));
            db.IdempotencyRecords.Add(old);
            await db.SaveChangesAsync(ct);
        }

        var response = await PostAsync("/payments", CreatePaymentJson(Guid.NewGuid(), 25.00m), key, ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False(response.Headers.Contains(ReplayedHeaderName));
    }

    private static string NewKey() => $"test_{Guid.NewGuid():N}";

    // Sent as an exact string, so the tests control the body bytes that are fingerprinted.
    private static string CreatePaymentJson(Guid orderId, decimal amount) =>
        $$"""{"orderId":"{{orderId}}","amount":{{amount.ToString(System.Globalization.CultureInfo.InvariantCulture)}},"currency":"EUR"}""";

    private async Task<HttpResponseMessage> PostAsync(string url, string? body, string? key, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        if (key is not null)
        {
            request.Headers.Add(HeaderName, key);
        }

        return await _client.SendAsync(request, ct);
    }

    private async Task<PaymentDto> CreateAuthorizedPaymentAsync(CancellationToken ct)
    {
        var created = await PostAsync("/payments", CreatePaymentJson(Guid.NewGuid(), 25.00m), NewKey(), ct);
        var payment = await created.Content.ReadFromJsonAsync<PaymentDto>(ct);
        Assert.NotNull(payment);

        var callback = await _client.PostAsJsonAsync(
            "/payment-provider/callbacks",
            new { providerReference = payment.ProviderReference, outcome = "authorized" },
            ct);
        Assert.Equal(HttpStatusCode.OK, callback.StatusCode);

        return payment;
    }

    private async Task<int> CountPaymentsForOrderAsync(Guid orderId, CancellationToken ct)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        return await db.Payments.CountAsync(p => p.OrderId == orderId, ct);
    }
}
