using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using TicketFlow.Application.Abstractions;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Email;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.Infrastructure.Persistence.Configurations;
using TicketFlow.Infrastructure.Realtime;

namespace TicketFlow.Infrastructure.Jobs;

/// <summary>
/// BACKGROUND JOB (queued by SeatAvailabilityPublisher when seats of a ticket type
/// with a waitlist change): hands freed seats to the people waiting, oldest first.
///
/// Each run does two things for ONE ticket type:
///  1. Tidy up open offers: offered order paid -> Accepted; expired -> Expired
///     (its seats were already released by ReleaseExpiredHoldsJob); cancelled -> Cancelled.
///  2. While the person at the FRONT of the queue fits into the free seats, hold
///     their seats in a new Pending order (15 minutes to pay) and mark them Offered.
///     If the front person wants 3 and only 2 are free, we stop: nobody behind them
///     may jump the queue (strict first come, first served).
///
/// SAFE TO RUN TWICE AT THE SAME TIME (two seats released at once = two queued runs):
/// making an offer updates ticket_types (xmin) AND the waitlist entry (xmin) in one
/// SaveChanges. If two runs pick the same person, only one save wins; the other gets
/// DbUpdateConcurrencyException, OptimisticRetry reloads, sees that person is already
/// Offered, and moves on to the next one. So nobody is offered twice and seats are
/// never held twice.
/// </summary>
public sealed class ProcessWaitlistJob
{
    /// <summary>Safety stop: at most this many offers per run (a later run continues).</summary>
    public const int MaxOffersPerRun = 50;

    private readonly AppDbContext _db;
    private readonly SeatAvailabilityPublisher _seats;
    private readonly IRealtimeNotifier _notifier;
    private readonly IEmailSender _emails;
    private readonly EmailOptions _emailOptions;
    private readonly ILogger<ProcessWaitlistJob> _logger;

    public ProcessWaitlistJob(
        AppDbContext db,
        SeatAvailabilityPublisher seats,
        IRealtimeNotifier notifier,
        IEmailSender emails,
        IOptions<EmailOptions> emailOptions,
        ILogger<ProcessWaitlistJob> logger)
    {
        _db = db;
        _seats = seats;
        _notifier = notifier;
        _emails = emails;
        _emailOptions = emailOptions.Value;
        _logger = logger;
    }

    /// <returns>How many new offers were made.</returns>
    public async Task<int> RunAsync(Guid ticketTypeId, CancellationToken cancellationToken)
    {
        await SweepOffersAsync(ticketTypeId, cancellationToken);

        var made = new List<Offer>();
        var skipped = new HashSet<Guid>(); // people who can't get an offer right now (see TryOfferNextAsync)

        while (made.Count < MaxOffersPerRun)
        {
            var step = await OptimisticRetry.ExecuteAsync(
                _db, _logger, $"Waitlist offer for ticket type {ticketTypeId}",
                attempt: () => TryOfferNextAsync(ticketTypeId, skipped, cancellationToken),
                onGiveUp: () => Step.Stop, // very busy: the next queued run carries on
                cancellationToken);
            _db.ChangeTracker.Clear();

            if (step.Kind == StepKind.Stop)
            {
                break;
            }

            if (step.Kind == StepKind.Skip)
            {
                skipped.Add(step.EntryId);
                continue;
            }

            made.Add(step.Offer!);
            Observability.TicketFlowMetrics.OrdersReserved.Add(1, Observability.TicketFlowMetrics.Tag("source", "waitlist"));
        }

        if (made.Count == 0)
        {
            return 0;
        }

        _logger.LogInformation("Waitlist: made {Count} offer(s) for ticket type {TicketTypeId}", made.Count, ticketTypeId);

        // Everything below happens AFTER the save, and none of it may undo an offer.
        await _seats.PublishAsync(new[] { ticketTypeId }, cancellationToken);
        foreach (var offer in made)
        {
            await _notifier.WaitlistOfferAsync(offer.UserId, offer.OrderId, offer.ExpiresAt, cancellationToken);
            await SendOfferEmailAsync(offer, cancellationToken);
        }

        return made.Count;
    }

    // ------------------------------------------------------------------ step 1: tidy offers

    private async Task SweepOffersAsync(Guid ticketTypeId, CancellationToken cancellationToken)
    {
        var offered = await _db.WaitlistEntries
            .Where(w => w.TicketTypeId == ticketTypeId && w.Status == WaitlistStatus.Offered)
            .ToListAsync(cancellationToken);
        if (offered.Count == 0)
        {
            return;
        }

        var orderIds = offered.Where(w => w.OfferOrderId is not null).Select(w => w.OfferOrderId!.Value).ToList();
        var statuses = await _db.Orders
            .AsNoTracking()
            .Where(o => orderIds.Contains(o.Id))
            .ToDictionaryAsync(o => o.Id, o => o.Status, cancellationToken);

        foreach (var entry in offered)
        {
            var status = entry.OfferOrderId is { } id && statuses.TryGetValue(id, out var s) ? s : OrderStatus.Expired;
            switch (status)
            {
                case OrderStatus.Paid:
                    entry.Accept();
                    break;
                case OrderStatus.Expired:
                    entry.Expire(); // the next person gets these seats in step 2
                    break;
                case OrderStatus.Cancelled or OrderStatus.Refunded:
                    entry.Cancel();
                    break;
                // Pending: still within the offer time (or about to be expired by ReleaseExpiredHoldsJob).
            }
        }

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another run tidied the same entries first. Nothing to do.
        }

        _db.ChangeTracker.Clear();
    }

    // ------------------------------------------------------------------ step 2: one offer

    private async Task<Step> TryOfferNextAsync(Guid ticketTypeId, HashSet<Guid> skipped, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        // TRACKED: we change Held, and EF must remember the xmin it read.
        var ticketType = await _db.TicketTypes.SingleOrDefaultAsync(t => t.Id == ticketTypeId, cancellationToken);
        if (ticketType is null)
        {
            return Step.Stop;
        }

        var evt = await _db.Events.AsNoTracking()
            .Where(e => e.Id == ticketType.EventId)
            .Select(e => new { e.Status, e.StartsAt })
            .SingleAsync(cancellationToken);
        if (evt.Status != EventStatus.Published || evt.StartsAt <= now)
        {
            return Step.Stop; // no point offering seats for a cancelled or started event
        }

        // The front of the queue (oldest Waiting entry), ignoring people skipped this run.
        var head = await _db.WaitlistEntries
            .Where(w => w.TicketTypeId == ticketTypeId && w.Status == WaitlistStatus.Waiting && !skipped.Contains(w.Id))
            .OrderBy(w => w.CreatedAt).ThenBy(w => w.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (head is null || head.Quantity > ticketType.Available)
        {
            return Step.Stop; // queue empty, or the front person doesn't fit yet (no queue jumping)
        }

        // Only ONE Pending order per person per event is allowed. If they are already
        // checking out something else for this event, leave them in line for the next run.
        var busy = await _db.Orders.AnyAsync(o =>
            o.UserId == head.UserId && o.EventId == head.EventId && o.Status == OrderStatus.Pending, cancellationToken);
        if (busy)
        {
            return Step.SkipEntry(head.Id);
        }

        // Same steps as a normal reservation: hold the seats, create the Pending order.
        ticketType.Hold(head.Quantity);
        var order = Order.CreatePending(
            head.UserId, head.EventId,
            new[] { (ticketType.Id, head.Quantity, ticketType.PriceLkr) },
            now, holdMinutes: WaitlistEntry.OfferMinutes);
        _db.Orders.Add(order);
        head.Offer(order.Id, now, order.ExpiresAt);

        // One transaction: INSERT order, UPDATE ticket_types (xmin), UPDATE waitlist entry (xmin).
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: OrderConfiguration.PendingOrderPerUserAndEventIndex
        })
        {
            // They started a normal checkout at this exact moment. Try again next run.
            _db.ChangeTracker.Clear();
            return Step.SkipEntry(head.Id);
        }

        return Step.Made(new Offer(head.Id, head.UserId, head.EventId, order.Id, head.Quantity, order.ExpiresAt));
    }

    // ------------------------------------------------------------------ email

    private async Task SendOfferEmailAsync(Offer offer, CancellationToken cancellationToken)
    {
        try
        {
            var user = await _db.Users.AsNoTracking().Where(u => u.Id == offer.UserId)
                .Select(u => new { u.Email, u.FullName }).SingleAsync(cancellationToken);
            var title = await _db.Events.AsNoTracking().Where(e => e.Id == offer.EventId)
                .Select(e => e.Title).SingleAsync(cancellationToken);
            var payUrl = $"{_emailOptions.WebBaseUrl.TrimEnd('/')}/orders/{offer.OrderId}/pay";

            await _emails.SendAsync(user.Email!, $"Your waitlist seats for {title} are ready",
                $"<p>Hi {WebUtility.HtmlEncode(user.FullName)},</p>" +
                $"<p>Good news: {offer.Quantity} ticket(s) for <b>{WebUtility.HtmlEncode(title)}</b> are now held for you.</p>" +
                $"<p>Pay within <b>{WaitlistEntry.OfferMinutes} minutes</b> (by {offer.ExpiresAt:HH:mm} UTC) or they go to the next person in line.</p>" +
                $"<p><a href=\"{payUrl}\">Pay now</a></p>",
                cancellationToken);
        }
        catch (Exception ex)
        {
            // The offer stands even if the email fails; the banner in the app shows it too.
            _logger.LogWarning(ex, "Could not email waitlist offer for order {OrderId}", offer.OrderId);
        }
    }

    // ------------------------------------------------------------------ small result types

    private sealed record Offer(Guid EntryId, Guid UserId, Guid EventId, Guid OrderId, int Quantity, DateTime ExpiresAt);

    private enum StepKind { Stop, Skip, Made }

    private sealed record Step(StepKind Kind, Guid EntryId, Offer? Offer)
    {
        public static readonly Step Stop = new(StepKind.Stop, Guid.Empty, null);

        public static Step SkipEntry(Guid entryId) => new(StepKind.Skip, entryId, null);

        public static Step Made(Offer offer) => new(StepKind.Made, offer.EntryId, offer);
    }
}
