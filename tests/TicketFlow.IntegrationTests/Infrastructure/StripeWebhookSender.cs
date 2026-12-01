using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TicketFlow.IntegrationTests.Infrastructure;

/// <summary>
/// Builds webhook calls that look exactly like Stripe's, signed the same way Stripe does:
///   Stripe-Signature: t={unix seconds},v1={hex(HMAC-SHA256(webhookSecret, "{t}.{body}"))}
/// So the API's real signature check runs in the tests, nothing is bypassed.
/// </summary>
public static class StripeWebhookSender
{
    /// <summary>JSON for a checkout.session.completed / expired event.</summary>
    public static string CheckoutSessionEvent(
        string type, Guid orderId, string sessionId, long amountTotal,
        string currency = "lkr", string paymentStatus = "paid", string? eventId = null, string? paymentIntentId = null)
    {
        var payload = new
        {
            id = eventId ?? $"evt_test_{Guid.NewGuid():N}",
            @object = "event",
            api_version = "2025-01-27.acacia",
            created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            livemode = false,
            pending_webhooks = 1,
            type,
            data = new
            {
                @object = new
                {
                    id = sessionId,
                    @object = "checkout.session",
                    mode = "payment",
                    status = type == "checkout.session.expired" ? "expired" : "complete",
                    payment_status = paymentStatus,
                    amount_total = amountTotal,
                    currency,
                    client_reference_id = orderId.ToString(),
                    payment_intent = paymentIntentId ?? $"pi_test_{Guid.NewGuid():N}",
                    metadata = new Dictionary<string, string> { ["orderId"] = orderId.ToString() }
                }
            }
        };

        return JsonSerializer.Serialize(payload);
    }

    /// <summary>Computes the Stripe-Signature header value for a body.</summary>
    public static string Sign(string body, string webhookSecret, DateTimeOffset? timestamp = null)
    {
        var t = (timestamp ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(webhookSecret));
        var signature = hmac.ComputeHash(Encoding.UTF8.GetBytes($"{t}.{body}"));
        return $"t={t},v1={Convert.ToHexString(signature).ToLowerInvariant()}";
    }

    /// <summary>POSTs a (by default correctly signed) webhook to the in-memory API.</summary>
    public static Task<HttpResponseMessage> PostAsync(HttpClient client, string body, string signatureHeader)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/stripe")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation("Stripe-Signature", signatureHeader);
        return client.SendAsync(request);
    }
}
