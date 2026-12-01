using TicketFlow.Domain.Entities;

namespace TicketFlow.Application.Abstractions;

/// <summary>One line shown on the payment page: "2 x VIP @ LKR 7,500".</summary>
public sealed record CheckoutLine(string Name, int Quantity, decimal UnitPriceLkr);

/// <summary>What the payment provider gives back: where to send the buyer.</summary>
public sealed record CheckoutSession(string SessionId, string Url, DateTime ExpiresAtUtc);

/// <summary>
/// Talks to the payment provider (Stripe today). Business code depends only on
/// this interface, so tests use a fake and we never call Stripe from a unit test.
/// </summary>
public interface IPaymentGateway
{
    /// <summary>False when no API key is configured (the app still runs; only payments are unavailable).</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// Creates a hosted payment page for the order. The amounts come from the
    /// order lines we pass in (prices from OUR database), never from the browser.
    /// </summary>
    /// <exception cref="PaymentsNotConfiguredException">No API key.</exception>
    /// <exception cref="PaymentGatewayException">The provider returned an error.</exception>
    Task<CheckoutSession> CreateCheckoutSessionAsync(
        Order order, IReadOnlyList<CheckoutLine> lines, string customerEmail, DateTime expiresAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>Closes a payment page so it can no longer be paid (used when an order is cancelled).</summary>
    Task ExpireCheckoutSessionAsync(string sessionId, CancellationToken cancellationToken = default);

    /// <summary>Gives the money back for a payment.</summary>
    Task RefundPaymentAsync(string paymentIntentId, string reason, CancellationToken cancellationToken = default);
}

/// <summary>Thrown when payments are used but no Stripe key is configured. The API answers 503.</summary>
public sealed class PaymentsNotConfiguredException : Exception
{
    public PaymentsNotConfiguredException() : base("Payments are not configured.")
    {
    }
}

/// <summary>Thrown when the payment provider rejects a request or can't be reached.</summary>
public sealed class PaymentGatewayException : Exception
{
    public PaymentGatewayException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}
