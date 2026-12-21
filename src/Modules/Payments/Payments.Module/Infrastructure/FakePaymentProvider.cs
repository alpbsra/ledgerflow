using LedgerFlow.Payments.Application;
using LedgerFlow.SharedKernel;

namespace LedgerFlow.Payments.Infrastructure;

// Stands in for a real payment provider until one is integrated.
// The reference is random on purpose: a real provider's id has nothing to do with ours.
internal sealed class FakePaymentProvider : IPaymentProvider
{
    public Task<string> SubmitAsync(Guid paymentId, Money amount, CancellationToken cancellationToken) =>
        Task.FromResult($"fake_{Guid.NewGuid():N}");
}
