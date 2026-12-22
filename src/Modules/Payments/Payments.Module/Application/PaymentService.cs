using LedgerFlow.Payments.Domain;
using LedgerFlow.Payments.Infrastructure;
using LedgerFlow.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace LedgerFlow.Payments.Application;

// The payment use cases. Endpoints (and later the queue consumer and the saga) call these;
// expected outcomes come back as PaymentOperationResult, never as exceptions.
internal sealed class PaymentService(
    IPaymentProvider paymentProvider,
    PaymentsDbContext dbContext,
    ILogger<PaymentService> logger)
{
    // One retry: enough when two requests collide by chance; a second conflict means the payment
    // is being changed repeatedly, and the caller is better off retrying later.
    private const int MaxAttempts = 2;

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
        var result = await WithConcurrencyRetryAsync(
            () => ChangeStatusAsync(paymentId, PaymentStatus.Captured, payment => payment.Capture(), cancellationToken),
            paymentId.ToString());
        if (result.Status == PaymentOperationStatus.Ok)
        {
            PaymentLog.PaymentCaptured(logger, paymentId);
        }

        return result;
    }

    public async Task<PaymentOperationResult> VoidAsync(Guid paymentId, CancellationToken cancellationToken)
    {
        var result = await WithConcurrencyRetryAsync(
            () => ChangeStatusAsync(paymentId, PaymentStatus.Voided, payment => payment.Void(), cancellationToken),
            paymentId.ToString());
        if (result.Status == PaymentOperationStatus.Ok)
        {
            PaymentLog.PaymentVoided(logger, paymentId);
        }

        return result;
    }

    // Called when the provider reports the bank's answer (today an HTTP callback, in Week 4 a queue message).
    // Providers retry, so a duplicate report is a normal case, not an error.
    public Task<PaymentOperationResult> ApplyProviderResultAsync(
        string providerReference,
        ProviderOutcome outcome,
        string? reason,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerReference);

        return WithConcurrencyRetryAsync(
            () => ApplyProviderResultOnceAsync(providerReference, outcome, reason, cancellationToken),
            providerReference);
    }

    // Retries the whole decision, never just the save: retrying the save would write
    // the same stale change again, which is exactly the lost update we want to prevent.
    private async Task<PaymentOperationResult> WithConcurrencyRetryAsync(
        Func<Task<PaymentOperationResult>> attempt,
        string paymentKey)
    {
        for (var attemptNumber = 1; ; attemptNumber++)
        {
            try
            {
                return await attempt();
            }
            catch (DbUpdateException exception) when (IsConcurrencyConflict(exception))
            {
                // The context still holds the stale payment. Without clearing it, the next query
                // would hand back that same object from memory instead of reading fresh data.
                dbContext.ChangeTracker.Clear();

                if (attemptNumber == MaxAttempts)
                {
                    PaymentLog.PaymentConcurrencyConflict(logger, paymentKey, attemptNumber);
                    return PaymentOperationResult.Conflict();
                }
            }
        }
    }

    // Both mean "the payment changed since we loaded it": the version check failed (xmin),
    // or the other request already wrote the history row with the sequence number we wanted.
    private static bool IsConcurrencyConflict(DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException
        || exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: PaymentsDbContext.StatusChangeSequenceIndexName,
        };

    private async Task<PaymentOperationResult> ApplyProviderResultOnceAsync(
        string providerReference,
        ProviderOutcome outcome,
        string? reason,
        CancellationToken cancellationToken)
    {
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
