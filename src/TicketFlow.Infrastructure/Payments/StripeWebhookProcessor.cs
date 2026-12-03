using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Stripe;
using Stripe.Checkout;
using TicketFlow.Application.Abstractions;
using TicketFlow.Application.Payments;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
// Our domain also has an "Event" class (concerts etc.); here "Event" means a Stripe event.
using Event = Stripe.Event;
using TicketFlow.Infrastructure.Observability;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.Infrastructure.Promotions;
using TicketFlow.Infrastructure.Realtime;

namespace TicketFlow.Infrastructure.Payments;

/// <summary>
/// Handles Stripe webhooks: Stripe calling US to say "this checkout was paid" or
/// "this checkout expired".
///
/// WHY CHECK THE SIGNATURE? The webhook URL is public. Anyone could POST
/// {"type":"checkout.session.completed"} and get free tickets. Stripe signs every
/// call with a secret only Stripe and we know (the "whsec_..." webhook secret):
/// Stripe-Signature = t=timestamp,v1=HMAC-SHA256(secret, "timestamp.body").
/// EventUtility.ConstructEvent recomputes that HMAC and rejects anything that
/// doesn't match, plus anything older than 5 minutes (stops replaying old calls).
///
/// WHY THE RAW BODY? The signature is over the exact bytes Stripe sent. If we let
/// ASP.NET parse the JSON into an object and serialize it again, spacing or field
/// order could change and the signature would no longer match.
///
/// WHY IDEMPOTENCY? Stripe delivers webhooks "at least once": the same event can
/// arrive twice (e.g. our 200 got lost and Stripe retried), several copies can
/// arrive at the same time, and events can arrive out of order. Handling an event
/// twice must not issue tickets twice or sell seats twice. So:
///   - we INSERT the event id into payment_events (primary key) FIRST;
///   - a second copy hits a unique violation -> "duplicate" -> do nothing, answer 200;
///   - the insert and all order/seat/ticket changes are in ONE database transaction.
///     If anything fails, the insert is rolled back too, so Stripe's retry will be
///     processed properly. If they were separate, a crash in between could either
///     lose the payment (event marked done, order not paid) or double-process it.
///
/// STATUS CODES: Stripe retries anything that isn't 2xx for days. So business
/// problems we can't fix by retrying (unknown order, amount mismatch) are LOGGED
/// and answered 200. Only real infrastructure failures (database down, etc.)
/// throw -> 500 -> Stripe retries later, which is what we want.
/// </summary>
public sealed class StripeWebhookProcessor : IPaymentWebhookProcessor
{
    /// <summary>Signatures older than this many seconds are rejected (Stripe's default).</summary>
    private const long SignatureToleranceSeconds = 300;

    private readonly AppDbContext _db;
    private readonly IPaymentGateway _payments;
    private readonly IQrSigner _qrSigner;
    private readonly StripeOptions _options;
    private readonly SeatAvailabilityPublisher _seats;
    private readonly ILogger<StripeWebhookProcessor> _logger;

    private readonly IBackgroundJobs _jobs;

    // Filled during one processing attempt, used AFTER the transaction commits.
    private readonly HashSet<Guid> _ticketTypesWithSeatChanges = new();
    private Guid? _paidOrderId;
    private string? _paymentOutcome; // "paid" or "refunded", for the payments metric

    public StripeWebhookProcessor(
        AppDbContext db,
        IPaymentGateway payments,
        IQrSigner qrSigner,
        IOptions<StripeOptions> options,
        SeatAvailabilityPublisher seats,
        IBackgroundJobs jobs,
        ILogger<StripeWebhookProcessor> logger)
    {
        _db = db;
        _payments = payments;
        _qrSigner = qrSigner;
        _options = options.Value;
        _seats = seats;
        _jobs = jobs;
        _logger = logger;
    }

    public async Task<WebhookOutcome> ProcessStripeEventAsync(string rawBody, string? signatureHeader, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.WebhookSecret))
        {
            _logger.LogError("Stripe webhook received but Stripe:WebhookSecret is not configured");
            return WebhookOutcome.NotConfigured;
        }

        // 1. Verify the signature (and parse the event) BEFORE trusting anything in the body.
        Event stripeEvent;
        try
        {
            stripeEvent = EventUtility.ConstructEvent(
                rawBody,
                signatureHeader ?? string.Empty,
                _options.WebhookSecret,
                tolerance: SignatureToleranceSeconds,
                throwOnApiVersionMismatch: false); // our SDK and the account's API version may differ; the fields we use are stable
        }
        catch (Exception ex) when (ex is StripeException or ArgumentException or FormatException or Newtonsoft.Json.JsonException)
        {
            _logger.LogWarning("Rejected Stripe webhook: {Reason}", ex.Message);
            return WebhookOutcome.InvalidSignature;
        }

        // A custom span so a webhook shows up as one named step in the trace view.
        using var activity = TicketFlowMetrics.ActivitySource.StartActivity("StripeWebhook");
        activity?.SetTag("stripe.event_id", stripeEvent.Id);
        activity?.SetTag("stripe.event_type", stripeEvent.Type);

        // 2. Handle it exactly once, retrying if buyers are updating the same seats.
        var outcome = await OptimisticRetry.ExecuteAsync(
            _db, _logger, $"Stripe event {stripeEvent.Id}",
            attempt: () => ProcessOnceAsync(stripeEvent, cancellationToken),
            // Let Stripe retry later (500) rather than lose a payment.
            onGiveUp: () => throw new InvalidOperationException($"Could not process Stripe event {stripeEvent.Id} because of repeated conflicts."),
            cancellationToken);

        // 3. Only after the commit: push the new seat numbers to open event pages, and
        //    queue the tickets email ("outbox-lite": we never queue work for a payment
        //    that might still roll back; SendMissingTicketEmailsJob covers a crash in
        //    the tiny gap between commit and queue).
        activity?.SetTag("ticketflow.outcome", outcome.ToString());
        if (outcome == WebhookOutcome.Processed)
        {
            if (_paymentOutcome is not null)
            {
                TicketFlowMetrics.PaymentsProcessed.Add(1, TicketFlowMetrics.Tag("outcome", _paymentOutcome));
            }

            await _seats.PublishAsync(_ticketTypesWithSeatChanges, cancellationToken);

            if (_paidOrderId is { } paidOrderId)
            {
                _jobs.EnqueueTicketEmail(paidOrderId);
            }
        }

        return outcome;
    }

    private async Task<WebhookOutcome> ProcessOnceAsync(Event stripeEvent, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        _ticketTypesWithSeatChanges.Clear(); // a retried attempt starts from scratch
        _paidOrderId = null;
        _paymentOutcome = null;

        // Everything below happens in ONE transaction (see class comment).
        // If we leave this method without CommitAsync, disposing it rolls everything back.
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);

        // a) Claim the event id. A copy being processed at the same moment by another
        //    request waits here on the primary key, then fails with 23505 once we commit.
        var paymentEvent = new PaymentEvent(stripeEvent.Id, stripeEvent.Type, now);
        _db.PaymentEvents.Add(paymentEvent);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            _db.ChangeTracker.Clear();
            _logger.LogInformation("Stripe event {EventId} ({Type}) already processed; ignoring duplicate", stripeEvent.Id, stripeEvent.Type);
            return WebhookOutcome.Duplicate;
        }

        // b) Do the actual work.
        var outcome = stripeEvent.Type switch
        {
            EventTypes.CheckoutSessionCompleted => await HandleCheckoutCompletedAsync(stripeEvent, now, cancellationToken),
            EventTypes.CheckoutSessionExpired => await HandleCheckoutExpiredAsync(stripeEvent, now, cancellationToken),
            _ => WebhookOutcome.Ignored
        };

        // c) Mark done and commit everything together.
        paymentEvent.MarkProcessed(now);
        await _db.SaveChangesAsync(cancellationToken); // may throw DbUpdateConcurrencyException -> whole attempt retried
        await transaction.CommitAsync(cancellationToken);

        _logger.LogInformation("Stripe event {EventId} ({Type}) -> {Outcome}", stripeEvent.Id, stripeEvent.Type, outcome);
        return outcome;
    }

    // ------------------------------------------------------------------ checkout.session.completed

    private async Task<WebhookOutcome> HandleCheckoutCompletedAsync(Event stripeEvent, DateTime now, CancellationToken cancellationToken)
    {
        if (stripeEvent.Data.Object is not Session session)
        {
            return WebhookOutcome.Ignored;
        }

        // "complete" can also mean "payment still processing" for slow methods; only "paid" counts.
        if (!string.Equals(session.PaymentStatus, "paid", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation("Checkout {SessionId} completed with payment_status {Status}; waiting", session.Id, session.PaymentStatus);
            return WebhookOutcome.Ignored;
        }

        var order = await LoadOrderAsync(session, cancellationToken);
        if (order is null)
        {
            _logger.LogError("Paid checkout {SessionId} does not match any order", session.Id);
            return WebhookOutcome.Ignored;
        }

        if (order.Status is OrderStatus.Paid or OrderStatus.Refunded)
        {
            // Same payment reported again (e.g. a different event id for the same session).
            _logger.LogInformation("Order {OrderId} is already {Status}; nothing to do", order.Id, order.Status);
            return WebhookOutcome.Ignored;
        }

        // Never trust that the amount is right: compare with OUR total (in minor units).
        var expectedAmount = StripePaymentGateway.ToMinorUnits(order.TotalLkr);
        if (session.AmountTotal != expectedAmount ||
            !string.Equals(session.Currency, _options.Currency, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogError(
                "AMOUNT MISMATCH for order {OrderId}: Stripe says {Amount} {Currency}, expected {Expected} {ExpectedCurrency}. Not fulfilling.",
                order.Id, session.AmountTotal, session.Currency, expectedAmount, _options.Currency);
            return WebhookOutcome.Ignored;
        }

        var paymentIntentId = session.PaymentIntentId ?? string.Empty;
        var ticketTypes = await LoadTicketTypesAsync(order, cancellationToken);

        if (order.Status == OrderStatus.Pending)
        {
            // Normal case: the seats are still held for this order -> make them sold.
            foreach (var item in order.Items)
            {
                ticketTypes[item.TicketTypeId].ConfirmSale(item.Quantity);
            }

            order.MarkPaid(paymentIntentId, now);
            OnOrderPaid(order, now);
            _paymentOutcome = "paid";
            return WebhookOutcome.Processed;
        }

        // Late payment: the order was Cancelled/Expired and its seats were released.
        // If the seats are still free, take them again and honour the payment.
        var seatsStillFree = order.Items.All(i => ticketTypes[i.TicketTypeId].Available >= i.Quantity);
        if (seatsStillFree)
        {
            foreach (var item in order.Items)
            {
                ticketTypes[item.TicketTypeId].Hold(item.Quantity);
                ticketTypes[item.TicketTypeId].ConfirmSale(item.Quantity);
                _ticketTypesWithSeatChanges.Add(item.TicketTypeId); // fewer seats left now
            }

            await PromoCodeUsage.ReclaimAsync(_db, order, cancellationToken); // its use was given back at cancel/expiry
            order.MarkPaid(paymentIntentId, now);
            OnOrderPaid(order, now);
            _paymentOutcome = "paid";
            _logger.LogWarning("Late payment for {Status} order {OrderId}: seats were still free, so the order is now Paid", "previously " + order.Status, order.Id);
            return WebhookOutcome.Processed;
        }

        // Seats are gone: give the money back. Stripe's idempotency key (refund-{paymentIntent})
        // means a retried webhook can never refund twice. If the refund call fails, the
        // exception rolls back this transaction and Stripe retries the webhook later.
        await _payments.RefundPaymentAsync(paymentIntentId, "Seats were no longer available when the payment completed", cancellationToken);
        order.MarkRefunded(paymentIntentId, now);
        _paymentOutcome = "refunded";
        _logger.LogWarning("Late payment for order {OrderId} could not be fulfilled (sold out); payment {PaymentIntentId} refunded", order.Id, paymentIntentId);
        return WebhookOutcome.Processed;
    }

    // ------------------------------------------------------------------ checkout.session.expired

    private async Task<WebhookOutcome> HandleCheckoutExpiredAsync(Event stripeEvent, DateTime now, CancellationToken cancellationToken)
    {
        if (stripeEvent.Data.Object is not Session session)
        {
            return WebhookOutcome.Ignored;
        }

        var order = await LoadOrderAsync(session, cancellationToken);

        // Only act if this is still the order's CURRENT payment page and it's unpaid.
        if (order is null || order.Status != OrderStatus.Pending || order.StripeSessionId != session.Id)
        {
            return WebhookOutcome.Ignored;
        }

        var ticketTypes = await LoadTicketTypesAsync(order, cancellationToken);
        order.Cancel(now);
        await PromoCodeUsage.ReleaseAsync(_db, order, cancellationToken); // promo use comes back
        foreach (var item in order.Items)
        {
            ticketTypes[item.TicketTypeId].Release(item.Quantity); // seats back on sale
            _ticketTypesWithSeatChanges.Add(item.TicketTypeId);
        }

        _logger.LogInformation("Checkout {SessionId} expired: order {OrderId} cancelled and seats released", session.Id, order.Id);
        return WebhookOutcome.Processed;
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// Issues one ticket per seat. Runs inside the same transaction as the payment:
    /// either the order is Paid AND has its tickets, or neither happened. A duplicate
    /// webhook never gets here (payment_events stops it), so tickets are issued once.
    /// </summary>
    private void OnOrderPaid(Order order, DateTime now)
    {
        var issued = 0;
        foreach (var item in order.Items)
        {
            for (var seat = 0; seat < item.Quantity; seat++)
            {
                _db.Tickets.Add(Ticket.Issue(order.Id, order.EventId, item.TicketTypeId, order.UserId, now, _qrSigner.Sign));
                issued++;
            }
        }

        // The email with the tickets PDF is queued after the commit (see ProcessStripeEventAsync).
        _paidOrderId = order.Id;
        _logger.LogInformation("Order {OrderId} paid ({Total} LKR): {Count} tickets issued", order.Id, order.TotalLkr, issued);
    }

    private async Task<Order?> LoadOrderAsync(Session session, CancellationToken cancellationToken)
    {
        // We put the order id into metadata (and client_reference_id) when creating the session.
        var raw = session.Metadata != null && session.Metadata.TryGetValue("orderId", out var fromMetadata)
            ? fromMetadata
            : session.ClientReferenceId;

        if (!Guid.TryParse(raw, out var orderId))
        {
            return null;
        }

        return await _db.Orders.Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == orderId, cancellationToken);
    }

    private Task<Dictionary<Guid, TicketType>> LoadTicketTypesAsync(Order order, CancellationToken cancellationToken)
    {
        // TRACKED: we change Held/Sold and need the xmin concurrency check.
        var ids = order.Items.Select(i => i.TicketTypeId).ToList();
        return _db.TicketTypes.Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, cancellationToken);
    }
}
