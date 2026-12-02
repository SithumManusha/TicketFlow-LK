using TicketFlow.Domain.Enums;
using TicketFlow.Domain.Exceptions;

namespace TicketFlow.Domain.Entities;

/// <summary>
/// A buyer's order for one event. It starts as Pending: the seats are HELD
/// (TicketType.Held) for a few minutes while the buyer pays.
///
/// Expired holds: ReleaseExpiredHoldsJob (every minute) calls Expire() on Pending
/// orders past ExpiresAt and gives their seats back. Paid -> Paid; cancelled by the
/// buyer -> Cancelled; payment arrived but seats were gone -> Refunded.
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

    /// <summary>Sum of all line totals before any discount, in LKR.</summary>
    public decimal SubtotalLkr { get; private set; }

    /// <summary>Promo code discount in LKR (0 when no code was used).</summary>
    public decimal DiscountLkr { get; private set; }

    /// <summary>What the buyer pays: SubtotalLkr - DiscountLkr. Stripe must charge exactly this.</summary>
    public decimal TotalLkr { get; private set; }

    /// <summary>The promo code used, if any (its id, and the text as it was at the time).</summary>
    public Guid? PromoCodeId { get; private set; }

    public string? PromoCode { get; private set; }

    public DateTime CreatedAt { get; private set; }

    /// <summary>When the seat hold ends if the order is still unpaid.</summary>
    public DateTime ExpiresAt { get; private set; }

    /// <summary>Filled in when the Stripe checkout is created (payments come later).</summary>
    public string? StripeSessionId { get; private set; }

    /// <summary>The Stripe-hosted payment page for StripeSessionId (re-used if the buyer clicks "Pay" again).</summary>
    public string? CheckoutUrl { get; private set; }

    /// <summary>Stripe's id for the actual payment (needed for refunds). Set when paid.</summary>
    public string? StripePaymentIntentId { get; private set; }

    /// <summary>When the payment was confirmed (UTC).</summary>
    public DateTime? PaidAt { get; private set; }

    /// <summary>
    /// When the tickets email was sent. The background job "claims" the order by
    /// setting this first, which stops two job runs emailing the same tickets.
    /// </summary>
    public DateTime? TicketsEmailedAt { get; private set; }

    /// <summary>When the "your event is tomorrow" reminder was sent (once per order).</summary>
    public DateTime? ReminderSentAt { get; private set; }

    public IReadOnlyCollection<OrderItem> Items => _items.AsReadOnly();

    /// <summary>True while a Stripe checkout page exists for this order and can still be used.</summary>
    public bool HasOpenCheckout(DateTime nowUtc) =>
        Status == OrderStatus.Pending && StripeSessionId is not null && CheckoutUrl is not null && nowUtc < ExpiresAt;

    /// <summary>
    /// Records that a Stripe Checkout Session was created for this order.
    ///
    /// Why the hold gets LONGER here: Stripe requires a checkout session to stay open
    /// for at least 30 minutes, but our seat hold is 10 minutes. If the hold ended
    /// first, a buyer could pay for seats we already gave back. So when checkout
    /// starts we extend the hold to match the session's expiry. The session and the
    /// hold then end together (Stripe tells us via the checkout.session.expired webhook).
    /// </summary>
    public void StartCheckout(string sessionId, string checkoutUrl, DateTime sessionExpiresAtUtc, DateTime nowUtc)
    {
        if (Status != OrderStatus.Pending)
        {
            throw new InvalidStateException($"Only pending orders can be paid (this one is {Status}).");
        }

        if (IsExpired(nowUtc))
        {
            throw new InvalidStateException("This order's seat hold has expired. Please reserve again.");
        }

        if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(checkoutUrl))
        {
            throw new ArgumentException("A checkout session id and URL are required.");
        }

        StripeSessionId = sessionId;
        CheckoutUrl = checkoutUrl;

        // Never SHORTEN an existing hold, only extend it.
        if (sessionExpiresAtUtc > ExpiresAt)
        {
            ExpiresAt = sessionExpiresAtUtc;
        }
    }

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

        order.SubtotalLkr = order._items.Sum(i => i.LineTotalLkr);
        order.TotalLkr = order.SubtotalLkr;
        return order;
    }

    /// <summary>
    /// Applies a promo code discount to a new Pending order. The caller has already
    /// taken a use of the code (PromoCode.Redeem) in the same transaction.
    /// </summary>
    public void ApplyPromo(PromoCode promo)
    {
        if (Status != OrderStatus.Pending || PromoCodeId is not null)
        {
            throw new InvalidStateException("A promo code can only be added once, to a pending order.");
        }

        PromoCodeId = promo.Id;
        PromoCode = promo.Code;
        DiscountLkr = promo.DiscountFor(SubtotalLkr);
        TotalLkr = SubtotalLkr - DiscountLkr;
    }

    /// <summary>True for a 100%-off order: nothing to pay, so no Stripe page is needed.</summary>
    public bool IsFree => TotalLkr == 0m;

    /// <summary>
    /// The payment succeeded. The CALLER must make sure the seats are really this
    /// buyer's (move them from Held to Sold, or re-hold them first) before calling this.
    ///
    /// Allowed from Pending (normal case, even if the hold time just passed: the seats
    /// are still held) and also from Cancelled/Expired: Stripe can report a payment
    /// AFTER we cancelled the order (e.g. the buyer paid in another tab), and if the
    /// seats are still free we would rather honour it than refund.
    /// </summary>
    public void MarkPaid(string paymentIntentId, DateTime nowUtc)
    {
        if (Status is OrderStatus.Paid or OrderStatus.Refunded)
        {
            throw new InvalidStateException($"This order is already {Status}.");
        }

        Status = OrderStatus.Paid;
        StripePaymentIntentId = paymentIntentId;
        PaidAt = nowUtc;
    }

    /// <summary>
    /// Money arrived but we couldn't give the seats, so the payment was refunded.
    /// </summary>
    public void MarkRefunded(string paymentIntentId, DateTime nowUtc)
    {
        if (Status is OrderStatus.Paid or OrderStatus.Refunded)
        {
            throw new InvalidStateException($"This order is already {Status}.");
        }

        Status = OrderStatus.Refunded;
        StripePaymentIntentId = paymentIntentId;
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
    /// The caller (ReleaseExpiredHoldsJob or BookingService) releases the seats.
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
