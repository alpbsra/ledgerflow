using LedgerFlow.SharedKernel;

namespace LedgerFlow.Payments.Domain;

internal sealed class Payment
{
    public const int ProviderReferenceMaxLength = 64;

    // The only place where the payment lifecycle rules live.
    // A status that is not a key here (Captured, Voided, Failed) is final.
    private static readonly Dictionary<PaymentStatus, PaymentStatus[]> AllowedTransitions = new()
    {
        [PaymentStatus.Created] = [PaymentStatus.Pending],
        [PaymentStatus.Pending] = [PaymentStatus.Authorized, PaymentStatus.Failed],
        [PaymentStatus.Authorized] = [PaymentStatus.Captured, PaymentStatus.Voided],
    };

    private readonly List<PaymentStatusChange> _statusChanges = [];

    // Used by EF Core only.
    private Payment()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrderId { get; private set; }

    public PaymentStatus Status { get; private set; }

    public Money Amount { get; private set; } = null!;

    public string? ProviderReference { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public IReadOnlyCollection<PaymentStatusChange> StatusChanges => _statusChanges.AsReadOnly();

    public static Payment Create(Guid orderId, Money amount)
    {
        if (orderId == Guid.Empty)
        {
            throw new ArgumentException("Order id is required.", nameof(orderId));
        }

        ArgumentNullException.ThrowIfNull(amount);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(amount.Amount, 0m);

        var payment = new Payment
        {
            Id = Guid.CreateVersion7(),
            OrderId = orderId,
            Status = PaymentStatus.Created,
            Amount = amount,
            CreatedAt = DateTimeOffset.UtcNow
        };

        payment.RecordStatusChange(null, PaymentStatus.Created, reason: null, payment.CreatedAt);
        return payment;
    }

    public bool CanTransitionTo(PaymentStatus target) =>
        AllowedTransitions.TryGetValue(Status, out var targets) && targets.Contains(target);

    // We sent the payment to the provider; the provider's own id comes back with it.
    public void Submit(string providerReference)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerReference);

        if (providerReference.Length > ProviderReferenceMaxLength)
        {
            throw new ArgumentException(
                $"Provider reference cannot be longer than {ProviderReferenceMaxLength} characters.",
                nameof(providerReference));
        }

        TransitionTo(PaymentStatus.Pending);
        ProviderReference = providerReference;
    }

    public void MarkAuthorized() => TransitionTo(PaymentStatus.Authorized);

    public void MarkFailed(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        if (reason.Length > PaymentStatusChange.ReasonMaxLength)
        {
            throw new ArgumentException(
                $"Reason cannot be longer than {PaymentStatusChange.ReasonMaxLength} characters.",
                nameof(reason));
        }

        TransitionTo(PaymentStatus.Failed, reason);
    }

    public void Capture() => TransitionTo(PaymentStatus.Captured);

    public void Void() => TransitionTo(PaymentStatus.Voided);

    private void TransitionTo(PaymentStatus target, string? reason = null)
    {
        if (!CanTransitionTo(target))
        {
            throw new InvalidOperationException($"Payment {Id} cannot move from {Status} to {target}.");
        }

        var from = Status;
        Status = target;
        RecordStatusChange(from, target, reason, DateTimeOffset.UtcNow);
    }

    // Requires the full history to be loaded (Include) when the payment comes from the database.
    // Otherwise the next sequence number repeats an existing one, and the unique index rejects the save.
    private void RecordStatusChange(PaymentStatus? from, PaymentStatus to, string? reason, DateTimeOffset occurredAt) =>
        _statusChanges.Add(PaymentStatusChange.Record(Id, _statusChanges.Count + 1, from, to, reason, occurredAt));
}
