using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TicketFlow.Application.Payments;

namespace TicketFlow.Api.Controllers;

/// <summary>
/// Stripe calls this URL (not a user). There is no JWT here: [AllowAnonymous].
/// Security comes from the Stripe-Signature header instead (see StripeWebhookProcessor).
///
/// Local testing with the Stripe CLI:
///   stripe listen --forward-to http://localhost:5107/api/webhooks/stripe
/// (it prints a "whsec_..." secret: put it in user-secrets as Stripe:WebhookSecret).
/// </summary>
[ApiController]
[Route("api/webhooks/stripe")]
[AllowAnonymous]
public class StripeWebhookController : ControllerBase
{
    private readonly IPaymentWebhookProcessor _processor;

    public StripeWebhookController(IPaymentWebhookProcessor processor)
    {
        _processor = processor;
    }

    /// <summary>Receives Stripe events (checkout.session.completed / expired).</summary>
    /// <response code="200">Processed, duplicate or ignored. Stripe stops retrying.</response>
    /// <response code="400">Invalid signature.</response>
    /// <response code="503">Webhook secret not configured (Stripe retries later).</response>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Receive(CancellationToken cancellationToken)
    {
        // Read the body as the exact raw text Stripe sent. The signature is computed over
        // these bytes, so we must NOT let model binding parse and re-serialize the JSON.
        // EnableBuffering lets the body be read again later (e.g. by logging) if needed.
        Request.EnableBuffering();
        string rawBody;
        using (var reader = new StreamReader(Request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true))
        {
            rawBody = await reader.ReadToEndAsync(cancellationToken);
        }
        Request.Body.Position = 0;

        var outcome = await _processor.ProcessStripeEventAsync(rawBody, Request.Headers["Stripe-Signature"].ToString(), cancellationToken);

        return outcome switch
        {
            WebhookOutcome.InvalidSignature => Problem(statusCode: StatusCodes.Status400BadRequest,
                title: "Bad Request", detail: "Invalid Stripe signature."),
            WebhookOutcome.NotConfigured => Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Service Unavailable", detail: "Stripe webhooks are not configured."),
            _ => Ok(new { status = outcome.ToString().ToLowerInvariant() })
        };
    }
}
