using LedgerFlow.SharedKernel;

namespace LedgerFlow.Payments.Domain;

internal sealed class Payment
{
    private Payment()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrderId { get; private set; }

    public PaymentStatus Status { get; private set; }

    public Money Amount { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    public static Payment Create(Guid orderId, Money amount)
    {
        if (orderId == Guid.Empty)
        {
            throw new ArgumentException("Order id is required.", nameof(orderId));
        }

        ArgumentNullException.ThrowIfNull(amount);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(amount.Amount, 0m);

        return new Payment
        {
            Id = Guid.CreateVersion7(),
            OrderId = orderId,
            Status = PaymentStatus.Created,
            Amount = amount,
            CreatedAt = DateTimeOffset.UtcNow
        };
    }
}
