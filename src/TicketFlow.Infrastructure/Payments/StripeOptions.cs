namespace TicketFlow.Infrastructure.Payments;

/// <summary>
/// Settings bound from the "Stripe" configuration section.
/// SecretKey and WebhookSecret are SECRETS: user-secrets in development,
/// environment variables / a vault in production, never appsettings.json or git.
/// </summary>
public sealed class StripeOptions
{
    public const string SectionName = "Stripe";

    /// <summary>"sk_test_..." for test mode. Empty = payments disabled (app still starts).</summary>
    public string SecretKey { get; set; } = string.Empty;

    /// <summary>"whsec_..." used to verify that webhook calls really come from Stripe.</summary>
    public string WebhookSecret { get; set; } = string.Empty;

    /// <summary>Where Stripe sends the buyer after paying. "{ORDER_ID}" is replaced with the order id.</summary>
    public string SuccessUrl { get; set; } = string.Empty;

    /// <summary>Where Stripe sends the buyer if they click "back". "{ORDER_ID}" is replaced too.</summary>
    public string CancelUrl { get; set; } = string.Empty;

    /// <summary>ISO currency code in lowercase, as Stripe expects.</summary>
    public string Currency { get; set; } = "lkr";
}
