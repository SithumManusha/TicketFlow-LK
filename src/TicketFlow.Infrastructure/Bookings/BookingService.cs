using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using TicketFlow.Infrastructure.Persistence.Configurations;
using TicketFlow.Application.Abstractions;
using TicketFlow.Application.Bookings;
using TicketFlow.Application.Common;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Domain.Exceptions;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.Infrastructure.Promotions;
using TicketFlow.Infrastructure.Observability;
using TicketFlow.Infrastructure.Realtime;

namespace TicketFlow.Infrastructure.Bookings;

/// <summary>
/// Reserves, cancels and starts payment for orders, safely when many people buy at once.
///
/// HOW OVERSELLING IS PREVENTED (optimistic concurrency, see docs/concurrency.md):
///  1. Load the ticket types (EF remembers each row's "xmin" version).
///  2. TicketType.Hold(qty) checks "enough seats?" in C# and increases Held.
///  3. SaveChanges sends: UPDATE ticket_types SET "Held" = ... WHERE "Id" = ... AND xmin = (version we loaded).
///     If another buyer saved first, xmin changed, 0 rows match, and EF throws
///     DbUpdateConcurrencyException. NOTHING from this attempt is saved (EF wraps
///     the order INSERT and the ticket UPDATE in one transaction).
///  4. OptimisticRetry forgets everything EF was tracking, waits a short random
///     time and runs the attempt again with fresh numbers (max 5 attempts).
///     Retries of a reservation LOCK the ticket_types rows (SELECT ... FOR UPDATE), so
///     under a big rush the losers queue up instead of losing race after race
///     (optimistic first, pessimistic on retry; see docs/load-test.md).
///  The database CHECK constraint (Sold + Held &lt;= Capacity) is the final safety net.
///
/// EXPIRED HOLDS: a Pending order past ExpiresAt keeps its seats Held until
/// ReleaseExpiredHoldsJob (every minute) expires it, Stripe's checkout.session.expired
/// webhook cancels it, the buyer cancels, or the same buyer orders again for that event.
/// </summary>
public sealed class BookingService : IBookingService
{
    private const string OrderNotFound = "Order not found.";
    private const string TooBusy = "Too many people are buying right now, please try again.";
    private const string AlreadyPending = "You already have a pending order for this event. Pay for it or cancel it first.";

    // Ticket types whose seats came back because this buyer's own old hold was expired inline.
    private readonly List<Guid> _staleReleasedTicketTypes = new();

    /// <summary>
    /// Stripe requires a checkout session to stay open at least 30 minutes.
    /// We ask for 31 minutes (a little safety margin) rounded up to the next
    /// 5-minute mark, so two clicks close together produce the same expiry and
    /// therefore the same Stripe idempotency key (= the same payment page).
    /// </summary>
    private static readonly TimeSpan CheckoutLifetime = TimeSpan.FromMinutes(31);

    private readonly AppDbContext _db;
    private readonly IValidator<ReserveRequest> _validator;
    private readonly IPaymentGateway _payments;
    private readonly ILogger<BookingService> _logger;
    private readonly SeatAvailabilityPublisher _seats;
    private readonly IQrSigner _qrSigner;
    private readonly IBackgroundJobs _jobs;

    public BookingService(
        AppDbContext db,
        IValidator<ReserveRequest> validator,
        IPaymentGateway payments,
        SeatAvailabilityPublisher seats,
        IQrSigner qrSigner,
        IBackgroundJobs jobs,
        ILogger<BookingService> logger)
    {
        _db = db;
        _validator = validator;
        _payments = payments;
        _seats = seats;
        _qrSigner = qrSigner;
        _jobs = jobs;
        _logger = logger;
    }

    // ===================================================================== Reserve

    public async Task<Result<OrderDto>> ReserveAsync(Guid userId, ReserveRequest request, CancellationToken cancellationToken = default)
    {
        // A custom span: in the trace view this groups the SQL statements, retries and
        // SignalR push of one reservation under the name "ReserveAsync".
        using var activity = TicketFlowMetrics.ActivitySource.StartActivity("ReserveAsync");
        activity?.SetTag("ticketflow.promo", !string.IsNullOrWhiteSpace(request.PromoCode));

        var validation = await _validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            activity?.SetTag("ticketflow.result", "invalid");
            return Result<OrderDto>.Invalid(validation);
        }

        activity?.SetTag("ticketflow.items", request.Items.Count);
        activity?.SetTag("ticketflow.quantity", request.Items.Sum(i => i.Quantity));

        var attemptNumber = 0;
        var result = await OptimisticRetry.ExecuteAsync(
            _db, _logger, $"Reserve for user {userId}",
            attempt: async () =>
            {
                _staleReleasedTicketTypes.Clear(); // each retry starts from scratch
                attemptNumber++;

                // 1st try: optimistic, no locks (the normal, quiet case).
                if (attemptNumber == 1)
                {
                    return await TryReserveOnceAsync(userId, request, lockRows: false, cancellationToken);
                }

                // We already lost a race, so this ticket type is "hot" (a big on-sale moment).
                // Retrying optimistically again would mostly lose again: with 500 buyers only
                // ONE wins each round. So retries queue up instead: SELECT ... FOR UPDATE locks
                // the ticket_types rows until our transaction ends, and the other retriers
                // wait their turn. Found with the k6 spike test (docs/load-test.md).
                await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
                var attemptResult = await TryReserveOnceAsync(userId, request, lockRows: true, cancellationToken);
                if (attemptResult.Succeeded)
                {
                    await transaction.CommitAsync(cancellationToken);
                }

                return attemptResult; // not committed = rolled back when disposed (nothing was written)
            },
            onGiveUp: () => Result<OrderDto>.Failure(ErrorType.Conflict, TooBusy),
            cancellationToken);

        // Saved: tell everyone looking at this event how many seats are left now.
        if (result.Succeeded)
        {
            await _seats.PublishAsync(request.Items.Select(i => i.TicketTypeId).Concat(_staleReleasedTicketTypes), cancellationToken);
            TicketFlowMetrics.OrdersReserved.Add(1, TicketFlowMetrics.Tag("source", "checkout"));
        }

        activity?.SetTag("ticketflow.result", result.Succeeded ? "reserved" : result.ErrorType.ToString());
        if (result.Succeeded)
        {
            activity?.SetTag("ticketflow.order_id", result.Value!.Id);
        }

        return result;
    }

    /// <summary>One complete reservation attempt. Throws DbUpdateConcurrencyException if it lost a race.</summary>
    private async Task<Result<OrderDto>> TryReserveOnceAsync(Guid userId, ReserveRequest request, bool lockRows, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var ticketTypeIds = request.Items.Select(i => i.TicketTypeId).ToList();

        // TRACKED on purpose: we will change Held and EF must remember the xmin it read.
        // With lockRows (a retry, inside a transaction) the rows are also locked until commit.
        // ORDER BY "Id": everyone locks in the same order, so two orders can't deadlock.
        var ticketTypes = lockRows
            ? await _db.TicketTypes
                .FromSql($"""SELECT *, xmin FROM ticket_types WHERE "Id" = ANY({ticketTypeIds.ToArray()}) ORDER BY "Id" FOR UPDATE""")
                .ToListAsync(cancellationToken)
            : await _db.TicketTypes
                .Where(t => ticketTypeIds.Contains(t.Id))
                .ToListAsync(cancellationToken);

        if (ticketTypes.Count != ticketTypeIds.Count)
        {
            return Result<OrderDto>.Failure(ErrorType.NotFound, "Ticket type not found.");
        }

        var eventIds = ticketTypes.Select(t => t.EventId).Distinct().ToList();
        if (eventIds.Count != 1)
        {
            return Result<OrderDto>.FieldError("Items", "All tickets in one order must be for the same event.");
        }

        var eventId = eventIds[0];
        var evt = await _db.Events
            .AsNoTracking()
            .Where(e => e.Id == eventId)
            .Select(e => new { e.Title, e.Status, e.StartsAt })
            .SingleAsync(cancellationToken);

        // Drafts and cancelled events behave like they don't exist for buyers.
        if (evt.Status != EventStatus.Published)
        {
            return Result<OrderDto>.Failure(ErrorType.NotFound, "Event not found.");
        }

        if (evt.StartsAt <= now)
        {
            return Result<OrderDto>.Failure(ErrorType.Conflict, "This event has already started.");
        }

        // One unpaid order per user per event keeps people from hoarding seats.
        var hasPendingOrder = await _db.Orders.AnyAsync(o =>
            o.UserId == userId && o.EventId == eventId && o.Status == OrderStatus.Pending && o.ExpiresAt > now,
            cancellationToken);
        if (hasPendingOrder)
        {
            return Result<OrderDto>.Failure(ErrorType.Conflict, AlreadyPending);
        }

        // This buyer's OWN old hold for this event may have run out without the background
        // job having cleaned it up yet (it runs every minute). Expire it right here and give
        // its seats back, otherwise the "one Pending order per user/event" index would block
        // the new order. Same transaction as the new order, so it's all-or-nothing.
        var staleOrders = await _db.Orders
            .Include(o => o.Items)
            .Where(o => o.UserId == userId && o.EventId == eventId && o.Status == OrderStatus.Pending && o.ExpiresAt <= now)
            .ToListAsync(cancellationToken);
        foreach (var stale in staleOrders)
        {
            stale.Expire(now);
            await PromoCodeUsage.ReleaseAsync(_db, stale, cancellationToken); // its promo use comes back too
            foreach (var item in stale.Items)
            {
                var staleTicketType = ticketTypes.SingleOrDefault(t => t.Id == item.TicketTypeId)
                    ?? await _db.TicketTypes.SingleAsync(t => t.Id == item.TicketTypeId, cancellationToken);
                staleTicketType.Release(item.Quantity);
                _staleReleasedTicketTypes.Add(item.TicketTypeId);
            }
        }

        // Promo code (optional): must exist for THIS event and be active/in its date window.
        // Loaded TRACKED: its UsedCount changes in the same transaction as the seat hold.
        PromoCode? promo = null;
        if (!string.IsNullOrWhiteSpace(request.PromoCode))
        {
            var code = PromoCode.Normalize(request.PromoCode);
            promo = await _db.PromoCodes.SingleOrDefaultAsync(p => p.EventId == eventId && p.Code == code, cancellationToken);
            var problem = promo is null ? "That promo code is not valid for this event." : promo.WhyNotUsable(now);
            if (problem is not null)
            {
                _db.ChangeTracker.Clear(); // the stale-order changes above must not leak into a later save
                return Result<OrderDto>.FieldError("PromoCode", problem);
            }
        }

        // Hold the seats (domain rule: never more than Available).
        var lines = new List<(Guid TicketTypeId, int Quantity, decimal UnitPriceLkr)>();
        foreach (var item in request.Items)
        {
            var ticketType = ticketTypes.Single(t => t.Id == item.TicketTypeId);
            try
            {
                ticketType.Hold(item.Quantity);
            }
            catch (SoldOutException ex)
            {
                TicketFlowMetrics.ReserveSoldOut.Add(1);
                // Nothing was saved yet; forget the partly-held entities.
                _db.ChangeTracker.Clear();
                return Result<OrderDto>.Failure(ErrorType.Conflict, ex.Message);
            }

            // The price comes from the DATABASE row, never from the request.
            lines.Add((ticketType.Id, item.Quantity, ticketType.PriceLkr));
        }

        var order = Order.CreatePending(userId, eventId, lines, now);
        if (promo is not null)
        {
            try
            {
                promo.Redeem(); // UsedCount + 1, saved together with the seat hold below
            }
            catch (InvalidStateException ex)
            {
                _db.ChangeTracker.Clear();
                return Result<OrderDto>.Failure(ErrorType.Conflict, ex.Message);
            }

            order.ApplyPromo(promo);
        }

        _db.Orders.Add(order);

        // One SaveChanges = one transaction: INSERT order + items, UPDATE ticket_types ... WHERE xmin = ...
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
            // The same user sent two orders at the same moment and the other one won.
            _db.ChangeTracker.Clear();
            return Result<OrderDto>.Failure(ErrorType.Conflict, AlreadyPending);
        }

        return Result<OrderDto>.Success(ToDto(order, evt.Title, ticketTypes.ToDictionary(t => t.Id, t => t.Name)));
    }

    // ===================================================================== Read

    public async Task<Result<OrderDto>> GetAsync(Guid userId, Guid orderId, CancellationToken cancellationToken = default)
    {
        // Filtering by UserId means someone else's order looks like "not found" (404, not 403).
        var order = await _db.Orders
            .AsNoTracking()
            .Include(o => o.Items)
            .SingleOrDefaultAsync(o => o.Id == orderId && o.UserId == userId, cancellationToken);

        if (order is null)
        {
            return Result<OrderDto>.Failure(ErrorType.NotFound, OrderNotFound);
        }

        return Result<OrderDto>.Success((await ToDtosAsync(new[] { order }, cancellationToken))[0]);
    }

    public async Task<IReadOnlyList<OrderDto>> ListMineAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var orders = await _db.Orders
            .AsNoTracking()
            .Include(o => o.Items)
            .Where(o => o.UserId == userId)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync(cancellationToken);

        return await ToDtosAsync(orders, cancellationToken);
    }

    // ===================================================================== Cancel

    public async Task<Result<bool>> CancelAsync(Guid userId, Guid orderId, CancellationToken cancellationToken = default)
    {
        // Releasing seats updates the same ticket_types rows buyers are fighting over,
        // so it uses the same optimistic retry loop as ReserveAsync.
        string? sessionToClose = null;
        var released = new List<Guid>();
        var result = await OptimisticRetry.ExecuteAsync(
            _db, _logger, $"Cancel order {orderId}",
            attempt: async () =>
            {
                var (attemptResult, sessionId, ticketTypeIds) = await TryCancelOnceAsync(userId, orderId, cancellationToken);
                sessionToClose = sessionId;
                released = ticketTypeIds;
                return attemptResult;
            },
            onGiveUp: () => Result<bool>.Failure(ErrorType.Conflict, TooBusy),
            cancellationToken);

        if (result.Succeeded)
        {
            await _seats.PublishAsync(released, cancellationToken); // seats are back on sale
        }

        // AFTER the cancel is saved: close the Stripe payment page so nobody can pay
        // for seats we just released. If this fails we only log it; if they still pay,
        // the Day 12 webhook re-holds the seats or refunds the money.
        if (result.Succeeded && sessionToClose is not null && _payments.IsConfigured)
        {
            try
            {
                await _payments.ExpireCheckoutSessionAsync(sessionToClose, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not expire Stripe session {SessionId} for cancelled order {OrderId}", sessionToClose, orderId);
            }
        }

        return result;
    }

    private async Task<(Result<bool> Result, string? SessionId, List<Guid> TicketTypeIds)> TryCancelOnceAsync(Guid userId, Guid orderId, CancellationToken cancellationToken)
    {
        var order = await _db.Orders
            .Include(o => o.Items)
            .SingleOrDefaultAsync(o => o.Id == orderId && o.UserId == userId, cancellationToken);

        if (order is null)
        {
            return (Result<bool>.Failure(ErrorType.NotFound, OrderNotFound), null, new List<Guid>());
        }

        if (order.Status != OrderStatus.Pending)
        {
            return (Result<bool>.Failure(ErrorType.Conflict, $"Only pending orders can be cancelled (this one is {order.Status})."), null, new List<Guid>());
        }

        var ticketTypeIds = order.Items.Select(i => i.TicketTypeId).ToList();
        var ticketTypes = await _db.TicketTypes
            .Where(t => ticketTypeIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, cancellationToken);

        order.Cancel(DateTime.UtcNow);
        await PromoCodeUsage.ReleaseAsync(_db, order, cancellationToken); // the code can be used by someone else again
        foreach (var item in order.Items)
        {
            ticketTypes[item.TicketTypeId].Release(item.Quantity); // seats go back on sale
        }

        await _db.SaveChangesAsync(cancellationToken);
        return (Result<bool>.Success(true), order.StripeSessionId, ticketTypeIds);
    }

    // ===================================================================== Checkout

    public async Task<Result<CheckoutDto>> StartCheckoutAsync(Guid userId, Guid orderId, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var order = await _db.Orders
            .Include(o => o.Items)
            .SingleOrDefaultAsync(o => o.Id == orderId && o.UserId == userId, cancellationToken);

        if (order is null)
        {
            return Result<CheckoutDto>.Failure(ErrorType.NotFound, OrderNotFound);
        }

        if (order.Status != OrderStatus.Pending)
        {
            return Result<CheckoutDto>.Failure(ErrorType.Conflict, $"Only pending orders can be paid (this one is {order.Status}).");
        }

        if (order.IsExpired(now))
        {
            return Result<CheckoutDto>.Failure(ErrorType.Conflict, "This order's seat hold has expired. Please reserve again.");
        }

        // Clicking "Pay" twice must not create two payment pages: re-use the open one.
        if (order.HasOpenCheckout(now))
        {
            return Result<CheckoutDto>.Success(new CheckoutDto(order.CheckoutUrl!, order.StripeSessionId!, order.ExpiresAt));
        }

        // 100% discount: nothing to charge (Stripe can't take a zero payment), confirm it here.
        if (order.IsFree)
        {
            return await CompleteFreeOrderAsync(userId, orderId, cancellationToken);
        }

        if (!_payments.IsConfigured)
        {
            return Result<CheckoutDto>.Failure(ErrorType.Unavailable, "Payments are not configured.");
        }

        var email = await _db.Users.Where(u => u.Id == userId).Select(u => u.Email!).SingleAsync(cancellationToken);
        var ticketTypeIds = order.Items.Select(i => i.TicketTypeId).ToList();
        var names = await _db.TicketTypes.Where(t => ticketTypeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, cancellationToken);
        var eventTitle = await _db.Events.Where(e => e.Id == order.EventId).Select(e => e.Title).SingleAsync(cancellationToken);

        // The amounts on the payment page come from the order (prices from our DB).
        // With a promo code we send ONE line with the discounted total, so Stripe's
        // amount_total is exactly order.TotalLkr (the webhook compares the two). Spreading
        // a discount over several lines could be off by a cent after rounding.
        var lines = order.DiscountLkr > 0
            ? new List<CheckoutLine>
            {
                new($"{eventTitle} - {order.Items.Sum(i => i.Quantity)} ticket(s), promo {order.PromoCode} (-{order.DiscountLkr:0.00} LKR)", 1, order.TotalLkr)
            }
            : order.Items
                .Select(i => new CheckoutLine($"{eventTitle} - {names[i.TicketTypeId]}", i.Quantity, i.UnitPriceLkr))
                .ToList();

        var expiresAt = RoundUpToFiveMinutes(now.Add(CheckoutLifetime));

        CheckoutSession session;
        try
        {
            session = await _payments.CreateCheckoutSessionAsync(order, lines, email, expiresAt, cancellationToken);
        }
        catch (PaymentGatewayException ex)
        {
            _logger.LogError(ex, "Creating a checkout session for order {OrderId} failed", orderId);
            return Result<CheckoutDto>.Failure(ErrorType.Unavailable, "The payment provider is not available right now. Please try again.");
        }

        // Domain rule: remember the session and extend the seat hold to match it.
        order.StartCheckout(session.SessionId, session.Url, session.ExpiresAtUtc, now);
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Checkout session {SessionId} created for order {OrderId}; hold extended to {ExpiresAt:o}",
            session.SessionId, orderId, order.ExpiresAt);

        return Result<CheckoutDto>.Success(new CheckoutDto(session.Url, session.SessionId, order.ExpiresAt));
    }

    // ===================================================================== Free orders

    /// <summary>
    /// A 100%-off order: move the held seats to sold, mark it paid and issue the
    /// tickets in one transaction (same steps as the Stripe webhook), then queue the email.
    /// Uses the optimistic retry loop because it updates ticket_types.
    /// </summary>
    private async Task<Result<CheckoutDto>> CompleteFreeOrderAsync(Guid userId, Guid orderId, CancellationToken cancellationToken)
    {
        var result = await OptimisticRetry.ExecuteAsync(
            _db, _logger, $"Free order {orderId}",
            attempt: async () =>
            {
                var now = DateTime.UtcNow;
                var order = await _db.Orders.Include(o => o.Items).SingleAsync(o => o.Id == orderId && o.UserId == userId, cancellationToken);
                if (order.Status != OrderStatus.Pending || order.IsExpired(now))
                {
                    return Result<CheckoutDto>.Failure(ErrorType.Conflict, "This order can no longer be confirmed.");
                }

                var ids = order.Items.Select(i => i.TicketTypeId).ToList();
                var ticketTypes = await _db.TicketTypes.Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, cancellationToken);
                foreach (var item in order.Items)
                {
                    ticketTypes[item.TicketTypeId].ConfirmSale(item.Quantity);
                    for (var seat = 0; seat < item.Quantity; seat++)
                    {
                        _db.Tickets.Add(Ticket.Issue(order.Id, order.EventId, item.TicketTypeId, order.UserId, now, _qrSigner.Sign));
                    }
                }

                order.MarkPaid($"free-{order.Id:N}", now);
                await _db.SaveChangesAsync(cancellationToken);
                return Result<CheckoutDto>.Success(new CheckoutDto($"/checkout/success?orderId={order.Id}", "free", now));
            },
            onGiveUp: () => Result<CheckoutDto>.Failure(ErrorType.Conflict, TooBusy),
            cancellationToken);

        if (result.Succeeded)
        {
            _jobs.EnqueueTicketEmail(orderId);
            TicketFlowMetrics.PaymentsProcessed.Add(1, TicketFlowMetrics.Tag("outcome", "free"));
            _logger.LogInformation("Order {OrderId} was free (100% promo): confirmed without Stripe", orderId);
        }

        return result;
    }

    // ===================================================================== helpers

    private static DateTime RoundUpToFiveMinutes(DateTime value)
    {
        var fiveMinutes = TimeSpan.FromMinutes(5).Ticks;
        var rounded = (value.Ticks + fiveMinutes - 1) / fiveMinutes * fiveMinutes;
        return new DateTime(rounded, DateTimeKind.Utc);
    }

    private async Task<List<OrderDto>> ToDtosAsync(IReadOnlyCollection<Order> orders, CancellationToken cancellationToken)
    {
        var eventIds = orders.Select(o => o.EventId).Distinct().ToList();
        var titles = await _db.Events.Where(e => eventIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Title, cancellationToken);

        var ticketTypeIds = orders.SelectMany(o => o.Items).Select(i => i.TicketTypeId).Distinct().ToList();
        var names = await _db.TicketTypes.Where(t => ticketTypeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, cancellationToken);

        return orders.Select(o => ToDto(o, titles[o.EventId], names)).ToList();
    }

    private static OrderDto ToDto(Order order, string eventTitle, IReadOnlyDictionary<Guid, string> ticketTypeNames) =>
        new(order.Id, order.EventId, eventTitle, order.Status, order.TotalLkr, order.CreatedAt, order.ExpiresAt,
            order.Items.Select(i => new OrderItemDto(
                i.TicketTypeId,
                ticketTypeNames.TryGetValue(i.TicketTypeId, out var name) ? name : string.Empty,
                i.Quantity, i.UnitPriceLkr, i.LineTotalLkr)).ToList(),
            order.SubtotalLkr, order.DiscountLkr, order.PromoCode);
}
