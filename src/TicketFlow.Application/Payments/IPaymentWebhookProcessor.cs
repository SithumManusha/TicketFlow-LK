namespace TicketFlow.Application.Payments;

/// <summary>What happened to a webhook call. The controller turns it into an HTTP status.</summary>
public enum WebhookOutcome
{
    /// <summary>Handled now (200).</summary>
    Processed,

    /// <summary>We've already handled this exact event before; nothing done (200).</summary>
    Duplicate,

    /// <summary>Valid, but nothing to do (event type we don't use, unknown order, amount mismatch...) (200).</summary>
    Ignored,

    /// <summary>The signature check failed: it didn't come from Stripe, or the body was changed (400).</summary>
    InvalidSignature,

    /// <summary>No webhook secret configured, so we can't verify anything (503: Stripe will retry later).</summary>
    NotConfigured
}

/// <summary>Verifies and handles payment provider webhooks (Stripe).</summary>
public interface IPaymentWebhookProcessor
{
    /// <param name="rawBody">The request body EXACTLY as received (needed for the signature check).</param>
    /// <param name="signatureHeader">The "Stripe-Signature" header.</param>
    Task<WebhookOutcome> ProcessStripeEventAsync(string rawBody, string? signatureHeader, CancellationToken cancellationToken = default);
}
