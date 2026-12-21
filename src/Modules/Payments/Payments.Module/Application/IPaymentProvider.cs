using LedgerFlow.SharedKernel;

namespace LedgerFlow.Payments.Application;

internal interface IPaymentProvider
{
    // Returns the provider's own reference for this payment.
    Task<string> SubmitAsync(Guid paymentId, Money amount, CancellationToken cancellationToken);
}