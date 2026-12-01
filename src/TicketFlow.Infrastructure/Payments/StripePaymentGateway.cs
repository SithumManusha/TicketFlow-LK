using Microsoft.Extensions.Options;
using Stripe;
using Stripe.Checkout;
using TicketFlow.Application.Abstractions;
using TicketFlow.Domain.Entities;

namespace TicketFlow.Infrastructure.Payments;

/// <summary>
/// IPaymentGateway implemented with Stripe Checkout (test mode while developing).
///
/// Stripe Checkout = a payment page hosted by Stripe. We never see or store card
/// numbers: we create a "Checkout Session", send the buyer to its URL, and Stripe
/// tells us the result later through a webhook (Day 12).
/// </summary>
public sealed class StripePaymentGateway : IPaymentGateway
{
    private readonly StripeOptions _options;
    private readonly StripeClient? _client;

    public StripePaymentGateway(IOptions<StripeOptions> options)
    {
        _options = options.Value;

        // No key = no client. The app starts normally; only payment calls fail (503).
        if (!string.IsNullOrWhiteSpace(_options.SecretKey))
        {
            _client = new StripeClient(_options.SecretKey);
        }
    }

    public bool IsConfigured => _client is not null;

    public async Task<CheckoutSession> CreateCheckoutSessionAsync(
        Order order, IReadOnlyList<CheckoutLine> lines, string customerEmail, DateTime expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        var client = RequireClient();
        var orderId = order.Id.ToString();

        var sessionOptions = new SessionCreateOptions
        {
            Mode = "payment",                   // one-off payment (not a subscription)
            ClientReferenceId = orderId,        // shows up in the Stripe dashboard
            CustomerEmail = customerEmail,      // pre-fills the email box on the payment page
            ExpiresAt = expiresAtUtc,           // Stripe: must be 30 min - 24 h from now
            SuccessUrl = _options.SuccessUrl.Replace("{ORDER_ID}", orderId),
            CancelUrl = _options.CancelUrl.Replace("{ORDER_ID}", orderId),

            // Metadata travels back to us in the webhook, so we know which order was paid.
            Metadata = new Dictionary<string, string> { ["orderId"] = orderId },
            PaymentIntentData = new SessionPaymentIntentDataOptions
            {
                Metadata = new Dictionary<string, string> { ["orderId"] = orderId }
            },

            LineItems = lines.Select(line => new SessionLineItemOptions
            {
                Quantity = line.Quantity,
                PriceData = new SessionLineItemPriceDataOptions
                {
                    Currency = _options.Currency,
                    // Stripe wants the SMALLEST currency unit as a whole number.
                    // LKR is a 2-decimal currency in Stripe, so LKR 2,500.00 -> 250000 (cents).
                    UnitAmount = ToMinorUnits(line.UnitPriceLkr),
                    ProductData = new SessionLineItemPriceDataProductDataOptions { Name = line.Name }
                }
            }).ToList()
        };

        // IDEMPOTENCY KEY: if this exact request is sent twice (a network retry, or two
        // clicks within the same 5-minute window that produce the same expiry), Stripe
        // returns the SAME session instead of creating a second one. The key includes the
        // expiry because Stripe rejects re-using a key with different parameters.
        var requestOptions = new RequestOptions
        {
            IdempotencyKey = $"checkout-{orderId}-{expiresAtUtc:yyyyMMddHHmm}"
        };

        try
        {
            var service = new SessionService(client);
            var session = await service.CreateAsync(sessionOptions, requestOptions, cancellationToken);
            return new CheckoutSession(session.Id, session.Url, session.ExpiresAt.ToUniversalTime());
        }
        catch (StripeException ex)
        {
            throw new PaymentGatewayException($"Stripe could not create the checkout session: {ex.StripeError?.Message ?? ex.Message}", ex);
        }
    }

    public async Task ExpireCheckoutSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        var client = RequireClient();
        try
        {
            await new SessionService(client).ExpireAsync(sessionId, cancellationToken: cancellationToken);
        }
        catch (StripeException ex)
        {
            throw new PaymentGatewayException($"Stripe could not expire session {sessionId}: {ex.StripeError?.Message ?? ex.Message}", ex);
        }
    }

    public async Task RefundPaymentAsync(string paymentIntentId, string reason, CancellationToken cancellationToken = default)
    {
        var client = RequireClient();
        var options = new RefundCreateOptions
        {
            PaymentIntent = paymentIntentId,
            Reason = "requested_by_customer",
            Metadata = new Dictionary<string, string> { ["reason"] = reason }
        };

        try
        {
            // Same payment = same key, so a retried webhook can never refund twice.
            await new RefundService(client).CreateAsync(options,
                new RequestOptions { IdempotencyKey = $"refund-{paymentIntentId}" }, cancellationToken);
        }
        catch (StripeException ex)
        {
            throw new PaymentGatewayException($"Stripe could not refund {paymentIntentId}: {ex.StripeError?.Message ?? ex.Message}", ex);
        }
    }

    /// <summary>LKR 1,234.50 -> 123450. Prices are validated to have at most 2 decimals.</summary>
    public static long ToMinorUnits(decimal amountLkr) => (long)decimal.Round(amountLkr * 100m, 0, MidpointRounding.AwayFromZero);

    private StripeClient RequireClient() => _client ?? throw new PaymentsNotConfiguredException();
}
