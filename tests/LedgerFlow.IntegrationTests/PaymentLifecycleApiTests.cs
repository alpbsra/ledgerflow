using System.Net;
using System.Net.Http.Json;
using LedgerFlow.Payments.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LedgerFlow.IntegrationTests;

[Collection("api")]
public sealed class PaymentLifecycleApiTests(LedgerFlowFactory factory)
{
    private const string CallbacksUrl = "/payment-provider/callbacks";

    private readonly HttpClient _client = factory.CreateDefaultClient(new IdempotencyKeyHandler());

    private sealed record PaymentDto(Guid Id, string Status, string? ProviderReference);

    [Fact]
    public async Task PaymentCanBeAuthorizedAndCaptured()
    {
        var ct = TestContext.Current.CancellationToken;
        var payment = await CreatePaymentAsync(ct);

        var callback = await SendCallbackAsync(payment.ProviderReference, "authorized", null, ct);
        Assert.Equal(HttpStatusCode.OK, callback.StatusCode);
        Assert.Equal("Authorized", await GetStatusAsync(payment.Id, ct));

        var capture = await _client.PostAsync($"/payments/{payment.Id}/capture", null, ct);
        Assert.Equal(HttpStatusCode.OK, capture.StatusCode);

        var captured = await capture.Content.ReadFromJsonAsync<PaymentDto>(ct);
        Assert.Equal("Captured", captured?.Status);
        Assert.Equal(4, await HistoryCountAsync(payment.Id, ct));
    }

    [Fact]
    public async Task AuthorizedPaymentCanBeVoided()
    {
        var ct = TestContext.Current.CancellationToken;
        var payment = await CreatePaymentAsync(ct);
        await SendCallbackAsync(payment.ProviderReference, "authorized", null, ct);

        var response = await _client.PostAsync($"/payments/{payment.Id}/void", null, ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Voided", await GetStatusAsync(payment.Id, ct));
    }

    [Fact]
    public async Task FailedPaymentCannotBeCaptured()
    {
        var ct = TestContext.Current.CancellationToken;
        var payment = await CreatePaymentAsync(ct);

        var callback = await SendCallbackAsync(payment.ProviderReference, "failed", "Insufficient funds", ct);
        Assert.Equal(HttpStatusCode.OK, callback.StatusCode);
        Assert.Equal("Failed", await GetStatusAsync(payment.Id, ct));

        var capture = await _client.PostAsync($"/payments/{payment.Id}/capture", null, ct);
        Assert.Equal(HttpStatusCode.Conflict, capture.StatusCode);
    }

    [Fact]
    public async Task CapturingAPendingPaymentReturnsConflictAsProblemDetails()
    {
        var ct = TestContext.Current.CancellationToken;
        var payment = await CreatePaymentAsync(ct);

        var response = await _client.PostAsync($"/payments/{payment.Id}/capture", null, ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await ProblemDetailsAssert.IsProblemDetailsAsync(response, 409, ct);
        Assert.Equal("Pending", await GetStatusAsync(payment.Id, ct));
    }

    [Fact]
    public async Task DuplicateCallbackIsAcceptedAndChangesNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var payment = await CreatePaymentAsync(ct);

        var first = await SendCallbackAsync(payment.ProviderReference, "authorized", null, ct);
        var second = await SendCallbackAsync(payment.ProviderReference, "authorized", null, ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("Authorized", await GetStatusAsync(payment.Id, ct));
        Assert.Equal(3, await HistoryCountAsync(payment.Id, ct));
    }

    [Fact]
    public async Task CallbackThatIsNoLongerValidIsAcceptedAndIgnored()
    {
        var ct = TestContext.Current.CancellationToken;
        var payment = await CreatePaymentAsync(ct);
        await SendCallbackAsync(payment.ProviderReference, "authorized", null, ct);

        // "failed" after "authorized": out of order or wrong, so ignored, but still answered with 200.
        var late = await SendCallbackAsync(payment.ProviderReference, "failed", "Declined", ct);

        Assert.Equal(HttpStatusCode.OK, late.StatusCode);
        Assert.Equal("Authorized", await GetStatusAsync(payment.Id, ct));
    }

    [Fact]
    public async Task CapturingAnUnknownPaymentReturnsNotFound()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await _client.PostAsync($"/payments/{Guid.NewGuid()}/capture", null, ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CallbackForAnUnknownReferenceReturnsNotFound()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await SendCallbackAsync($"fake_{Guid.NewGuid():N}", "authorized", null, ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("fake_ref", "maybe", null)]
    [InlineData("", "authorized", null)]
    [InlineData("fake_ref", "failed", null)]
    public async Task InvalidCallbackReturnsBadRequest(string providerReference, string outcome, string? reason)
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await SendCallbackAsync(providerReference, outcome, reason, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<PaymentDto> CreatePaymentAsync(CancellationToken ct)
    {
        var response = await _client.PostAsJsonAsync(
            "/payments", new { orderId = Guid.NewGuid(), amount = 50m, currency = "EUR" }, ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var payment = await response.Content.ReadFromJsonAsync<PaymentDto>(ct);
        Assert.NotNull(payment);
        Assert.NotNull(payment.ProviderReference);
        return payment;
    }

    private Task<HttpResponseMessage> SendCallbackAsync(
        string? providerReference, string outcome, string? reason, CancellationToken ct) =>
        _client.PostAsJsonAsync(CallbacksUrl, new { providerReference, outcome, reason }, ct);

    private async Task<string?> GetStatusAsync(Guid paymentId, CancellationToken ct)
    {
        var payment = await _client.GetFromJsonAsync<PaymentDto>($"/payments/{paymentId}", ct);
        return payment?.Status;
    }

    private async Task<int> HistoryCountAsync(Guid paymentId, CancellationToken ct)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var payment = await db.Payments
            .AsNoTracking()
            .Include(p => p.StatusChanges)
            .SingleAsync(p => p.Id == paymentId, ct);
        return payment.StatusChanges.Count;
    }
}
