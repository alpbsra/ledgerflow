using LedgerFlow.Payments.Domain;
using LedgerFlow.Payments.Infrastructure;
using LedgerFlow.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LedgerFlow.Payments.Application;

// The payment use cases. Endpoints (and later the queue consumer and the saga) call these;
// expected outcomes come back as PaymentOperationResult, never as exceptions.
internal sealed class PaymentService(
    IPaymentProvider paymentProvider,
    PaymentsDbContext dbContext,
    ILogger<PaymentService> logger)
{
    // Every change appends a history row numbered from the loaded history,
    // so a payment that will be changed must always be loaded with its history.
    private IQueryable<Payment> PaymentsWithHistory => dbContext.Payments.Include(p => p.StatusChanges);

    public async Task<Payment> CreateAsync(Guid orderId, Money amount, CancellationToken cancellationToken)
    {
        var payment = Payment.Create(orderId, amount);

        // Known gap (dual-write): the provider is called before we save. If the save fails,
        // the provider has a payment we do not know about. The outbox fixes this in Week 4.
        var providerReference = await paymentProvider.SubmitAsync(payment.Id, payment.Amount, cancellationToken);
        payment.Submit(providerReference);

        dbContext.Payments.Add(payment);
        await dbContext.SaveChangesAsync(cancellationToken);

        PaymentLog.PaymentSubmitted(logger, payment.Id, providerReference);
        return payment;
    }

    public async Task<PaymentOperationResult> CaptureAsync(Guid paymentId, CancellationToken cancellationToken)
    {
        var result = await ChangeStatusAsync(paymentId, PaymentStatus.Captured, payment => payment.Capture(), cancellationToken);
        if (result.Status == PaymentOperationStatus.Ok)
        {
            PaymentLog.PaymentCaptured(logger, paymentId);
        }

        return result;
    }

    public async Task<PaymentOperationResult> VoidAsync(Guid paymentId, CancellationToken cancellationToken)
    {
        var result = await ChangeStatusAsync(paymentId, PaymentStatus.Voided, payment => payment.Void(), cancellationToken);
        if (result.Status == PaymentOperationStatus.Ok)
        {
            PaymentLog.PaymentVoided(logger, paymentId);
        }

        return result;
    }

    // Called when the provider reports the bank's answer (today an HTTP callback, in Week 4 a queue message).
    // Providers retry, so a duplicate report is a normal case, not an error.
    public async Task<PaymentOperationResult> ApplyProviderResultAsync(
        string providerReference,
        ProviderOutcome outcome,
        string? reason,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerReference);

        var payment = await PaymentsWithHistory
            .SingleOrDefaultAsync(p => p.ProviderReference == providerReference, cancellationToken);
        if (payment is null)
        {
            return PaymentOperationResult.NotFound();
        }

        var target = outcome switch
        {
            ProviderOutcome.Authorized => PaymentStatus.Authorized,
            ProviderOutcome.Failed => PaymentStatus.Failed,
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "Unknown provider outcome."),
        };

        // Checked before CanTransitionTo: Authorized -> Authorized is not in the table,
        // but a repeated "authorized" report is a duplicate, not an invalid move.
        if (payment.Status == target)
        {
            PaymentLog.ProviderResultIgnored(logger, providerReference, outcome, payment.Status);
            return PaymentOperationResult.AlreadyApplied(payment);
        }

        if (!payment.CanTransitionTo(target))
        {
            PaymentLog.ProviderResultIgnored(logger, providerReference, outcome, payment.Status);
            return PaymentOperationResult.NotAllowed(payment);
        }

        if (outcome == ProviderOutcome.Failed)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
            payment.MarkFailed(reason);
        }
        else
        {
            payment.MarkAuthorized();
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        PaymentLog.ProviderResultApplied(logger, payment.Id, payment.Status);
        return PaymentOperationResult.Ok(payment);
    }

    private async Task<PaymentOperationResult> ChangeStatusAsync(
        Guid paymentId,
        PaymentStatus target,
        Action<Payment> change,
        CancellationToken cancellationToken)
    {
        var payment = await PaymentsWithHistory.SingleOrDefaultAsync(p => p.Id == paymentId, cancellationToken);
        if (payment is null)
        {
            return PaymentOperationResult.NotFound();
        }

        if (!payment.CanTransitionTo(target))
        {
            return PaymentOperationResult.NotAllowed(payment);
        }

        change(payment);
        await dbContext.SaveChangesAsync(cancellationToken);

        return PaymentOperationResult.Ok(payment);
    }
}
