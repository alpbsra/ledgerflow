namespace LedgerFlow.Payments.Api;

internal sealed record CreatePaymentRequest(Guid OrderId, decimal Amount, string Currency);

internal sealed record PaymentResponse(
    Guid Id,
    Guid OrderId,
    string Status,
    decimal Amount,
    string Currency,
    string? ProviderReference,
    DateTimeOffset CreatedAt);

// The provider's format. Fields are nullable because the body comes from outside and is validated by hand.
internal sealed record ProviderCallbackRequest(string? ProviderReference, string? Outcome, string? Reason);
