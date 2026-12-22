using LedgerFlow.Payments.Domain;

namespace LedgerFlow.Payments.Application;

internal sealed record PaymentOperationResult(PaymentOperationStatus Status, Payment? Payment)
{
    public static PaymentOperationResult Ok(Payment payment) => new(PaymentOperationStatus.Ok, payment);

    public static PaymentOperationResult NotFound() => new(PaymentOperationStatus.NotFound, null);

    public static PaymentOperationResult NotAllowed(Payment payment) => new(PaymentOperationStatus.NotAllowed, payment);

    public static PaymentOperationResult AlreadyApplied(Payment payment) => new(PaymentOperationStatus.AlreadyApplied, payment);

    public static PaymentOperationResult Conflict() => new(PaymentOperationStatus.Conflict, null);
}
