namespace LedgerFlow.Payments.Application;

// The provider's answer, in the provider's vocabulary (separate from PaymentStatus on purpose).
internal enum ProviderOutcome
{
    Authorized,
    Failed,
}
