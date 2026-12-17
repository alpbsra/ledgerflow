namespace LedgerFlow.Payments.Domain;

// One row of a payment's history. Append-only: created by Payment, never changed.
internal sealed class PaymentStatusChange
{
    public const int ReasonMaxLength = 200;

    // Used by EF Core only.
    private PaymentStatusChange()
    {
    }

    public Guid Id { get; private set; }

    public Guid PaymentId { get; private set; }

    // Position in the payment's history: 1, 2, 3... Unique per payment.
    public int Sequence { get; private set; }

    // Null only for the first row, when the payment is created.
    public PaymentStatus? FromStatus { get; private set; }

    public PaymentStatus ToStatus { get; private set; }

    public string? Reason { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    internal static PaymentStatusChange Record(
        Guid paymentId,
        int sequence,
        PaymentStatus? from,
        PaymentStatus to,
        string? reason,
        DateTimeOffset occurredAt) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            PaymentId = paymentId,
            Sequence = sequence,
            FromStatus = from,
            ToStatus = to,
            Reason = reason,
            OccurredAt = occurredAt
        };
}
