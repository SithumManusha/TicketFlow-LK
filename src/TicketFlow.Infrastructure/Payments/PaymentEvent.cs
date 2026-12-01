namespace TicketFlow.Infrastructure.Payments;

/// <summary>
/// One Stripe webhook event we have handled. Its PRIMARY KEY is Stripe's event id
/// ("evt_..."), so the database itself refuses to store the same event twice.
/// That's what makes the webhook idempotent: see StripeWebhookProcessor.
/// </summary>
public class PaymentEvent
{
    // For EF Core only.
    private PaymentEvent()
    {
    }

    public PaymentEvent(string stripeEventId, string type, DateTime receivedAtUtc)
    {
        StripeEventId = stripeEventId;
        Type = type;
        ReceivedAt = receivedAtUtc;
    }

    /// <summary>Stripe's event id, e.g. "evt_1Q...". Primary key.</summary>
    public string StripeEventId { get; private set; } = string.Empty;

    /// <summary>e.g. "checkout.session.completed".</summary>
    public string Type { get; private set; } = string.Empty;

    public DateTime ReceivedAt { get; private set; }

    /// <summary>When handling finished (set in the same transaction as the order changes).</summary>
    public DateTime? ProcessedAt { get; private set; }

    public void MarkProcessed(DateTime nowUtc) => ProcessedAt = nowUtc;
}
