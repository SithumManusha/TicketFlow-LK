using TicketFlow.Domain.Enums;
using TicketFlow.Domain.Exceptions;

namespace TicketFlow.Domain.Entities;

/// <summary>
/// A buyer's order for one event. It starts as Pending: the seats are HELD
/// (TicketType.Held) for a few minutes while the buyer pays.
///
/// Expired holds: until the background job arrives (Hangfire, Day 20), nothing
/// automatically expires a Pending order, so its seats stay Held until the buyer
/// cancels. Expire() already contains the rule the job will use.
/// </summary>
public class Order
{
    /// <summary>How long seats are held for an unpaid order.</summary>
    public const int DefaultHoldMinutes = 10;

    private readonly List<OrderItem> _items = new();

    // For EF Core only.
    private Order()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>The buyer.</summary>
    public Guid UserId { get; private set; }

    public Guid EventId { get; private set; }

    public OrderStatus Status { get; private set; }

    /// <summary>Sum of all line totals, in LKR.</summary>
    public decimal TotalLkr { get; private set; }

    public DateTime CreatedAt { get; private set; }

    /// <summary>When the seat hold ends if the order is still unpaid.</summary>
    public DateTime ExpiresAt { get; private set; }

    /// <summary>Filled in when the Stripe checkout is created (payments come later).</summary>
    public string? StripeSessionId { get; private set; }

    public IReadOnlyCollection<OrderItem> Items => _items.AsReadOnly();

    /// <summary>
    /// Creates a Pending order. The caller must already have held the seats
    /// (TicketType.Hold) and passes the prices read from the database.
    /// </summary>
    public static Order CreatePending(
        Guid userId,
        Guid eventId,
        IEnumerable<(Guid TicketTypeId, int Quantity, decimal UnitPriceLkr)> items,
        DateTime nowUtc,
        int holdMinutes = DefaultHoldMinutes)
    {
        var lines = items.ToList();
        if (lines.Count == 0)
        {
            throw new ArgumentException("An order needs at least one item.", nameof(items));
        }
        if (lines.Any(l => l.Quantity <= 0))
        {
            throw new ArgumentException("Every item needs a quantity of at least 1.", nameof(items));
        }
        if (holdMinutes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(holdMinutes));
        }

        var order = new Order
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            EventId = eventId,
            Status = OrderStatus.Pending,
            CreatedAt = nowUtc,
            ExpiresAt = nowUtc.AddMinutes(holdMinutes)
        };

        foreach (var line in lines)
        {
            order._items.Add(new OrderItem(order.Id, line.TicketTypeId, line.Quantity, line.UnitPriceLkr));
        }

        order.TotalLkr = order._items.Sum(i => i.LineTotalLkr);
        return order;
    }

    /// <summary>True if the order is Expired, or still Pending but past its hold time.</summary>
    public bool IsExpired(DateTime nowUtc) =>
        Status == OrderStatus.Expired || (Status == OrderStatus.Pending && nowUtc >= ExpiresAt);

    /// <summary>The buyer gives up. Only Pending orders can be cancelled. The caller releases the seats.</summary>
    public void Cancel(DateTime nowUtc)
    {
        if (Status != OrderStatus.Pending)
        {
            throw new InvalidStateException($"Only pending orders can be cancelled (this one is {Status}).");
        }

        Status = OrderStatus.Cancelled;
    }

    /// <summary>
    /// Mark an unpaid order as Expired once its hold time has passed.
    /// The caller (the Day 20 background job) releases the seats.
    /// </summary>
    public void Expire(DateTime nowUtc)
    {
        if (Status != OrderStatus.Pending)
        {
            throw new InvalidStateException($"Only pending orders can expire (this one is {Status}).");
        }

        if (nowUtc < ExpiresAt)
        {
            throw new InvalidStateException("This order's hold has not expired yet.");
        }

        Status = OrderStatus.Expired;
    }
}
