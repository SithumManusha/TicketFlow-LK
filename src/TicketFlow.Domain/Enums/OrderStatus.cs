namespace TicketFlow.Domain.Enums;

/// <summary>
/// Life cycle of an order. Stored as text in the database.
/// Pending (seats held, waiting for payment) -> Paid, or -> Expired / Cancelled.
/// </summary>
public enum OrderStatus
{
    /// <summary>Seats are held for the buyer for a few minutes while they pay.</summary>
    Pending = 0,

    /// <summary>Payment confirmed by the Stripe webhook; one ticket per seat has been issued.</summary>
    Paid = 1,

    /// <summary>The buyer didn't pay in time; the seats go back on sale.</summary>
    Expired = 2,

    /// <summary>The buyer cancelled; the seats go back on sale.</summary>
    Cancelled = 3,

    /// <summary>
    /// Money arrived but we could not give the seats (e.g. payment completed after the
    /// order was cancelled and the seats were sold to someone else), so it was refunded.
    /// </summary>
    Refunded = 4
}
