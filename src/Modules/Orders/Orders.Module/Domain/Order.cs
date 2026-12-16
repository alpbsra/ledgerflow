using LedgerFlow.SharedKernel;

namespace LedgerFlow.Orders.Domain;

internal sealed class Order
{
    // Used by EF Core only.
    private Order()
    {
    }

    public Guid Id { get; private set; }

    public OrderStatus Status { get; private set; }

    public Money Total { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    public static Order Create(Money total)
    {
        ArgumentNullException.ThrowIfNull(total);

        return new Order
        {
            Id = Guid.CreateVersion7(),
            Status = OrderStatus.Pending,
            Total = total,
            CreatedAt = DateTimeOffset.UtcNow
        };
    }
}