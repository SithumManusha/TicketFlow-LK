using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TicketFlow.Application.Bookings;
using TicketFlow.Application.Common;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Domain.Exceptions;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.Bookings;

/// <summary>
/// Reserves and cancels seats safely when many people buy at the same time.
///
/// HOW OVERSELLING IS PREVENTED (optimistic concurrency, see docs/concurrency.md):
///  1. Load the ticket types (EF remembers each row's "xmin" version).
///  2. TicketType.Hold(qty) checks "enough seats?" in C# and increases Held.
///  3. SaveChanges sends: UPDATE ticket_types SET "Held" = ... WHERE "Id" = ... AND xmin = (version we loaded).
///     If another buyer saved first, xmin changed, 0 rows match, and EF throws
///     DbUpdateConcurrencyException. NOTHING from this attempt is saved (EF wraps
///     the order INSERT and the ticket UPDATE in one transaction).
///  4. We forget everything EF was tracking, wait a short random time and start
///     again from step 1 with fresh numbers. After 5 failed attempts we give up
///     with a friendly 409 instead of making the buyer wait forever.
///  The database CHECK constraint (Sold + Held &lt;= Capacity) is the final safety net.
///
/// EXPIRED HOLDS: a Pending order past ExpiresAt keeps its seats Held until the
/// Hangfire job (Day 20) expires it. Until then, seats come back only on cancel.
/// </summary>
public sealed class BookingService : IBookingService
{
    private const int MaxAttempts = 5;
    private const string OrderNotFound = "Order not found.";

    private readonly AppDbContext _db;
    private readonly IValidator<ReserveRequest> _validator;
    private readonly ILogger<BookingService> _logger;

    public BookingService(AppDbContext db, IValidator<ReserveRequest> validator, ILogger<BookingService> logger)
    {
        _db = db;
        _validator = validator;
        _logger = logger;
    }

    // ===================================================================== Reserve

    public async Task<Result<OrderDto>> ReserveAsync(Guid userId, ReserveRequest request, CancellationToken cancellationToken = default)
    {
        var validation = await _validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result<OrderDto>.Invalid(validation);
        }

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                return await TryReserveOnceAsync(userId, request, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Someone else changed one of our ticket rows between our read and our save.
                _logger.LogInformation(
                    "Reserve conflict for user {UserId}, attempt {Attempt}/{MaxAttempts}; retrying with fresh data",
                    userId, attempt, MaxAttempts);

                // Throw away the stale entities so the next attempt re-reads the database.
                _db.ChangeTracker.Clear();

                if (attempt < MaxAttempts)
                {
                    await BackoffAsync(attempt, cancellationToken);
                }
            }
        }

        _logger.LogWarning("Reserve for user {UserId} gave up after {MaxAttempts} attempts", userId, MaxAttempts);
        return Result<OrderDto>.Failure(ErrorType.Conflict, "Too many people are buying right now, please try again.");
    }

    /// <summary>One complete reservation attempt. Throws DbUpdateConcurrencyException if it lost a race.</summary>
    private async Task<Result<OrderDto>> TryReserveOnceAsync(Guid userId, ReserveRequest request, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var ticketTypeIds = request.Items.Select(i => i.TicketTypeId).ToList();

        // TRACKED on purpose: we will change Held and EF must remember the xmin it read.
        var ticketTypes = await _db.TicketTypes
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
            return Result<OrderDto>.Failure(ErrorType.Conflict,
                "You already have a pending order for this event. Pay for it or cancel it first.");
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
                // Nothing was saved yet; forget the partly-held entities.
                _db.ChangeTracker.Clear();
                return Result<OrderDto>.Failure(ErrorType.Conflict, ex.Message);
            }

            // The price comes from the DATABASE row, never from the request.
            lines.Add((ticketType.Id, item.Quantity, ticketType.PriceLkr));
        }

        var order = Order.CreatePending(userId, eventId, lines, now);
        _db.Orders.Add(order);

        // One SaveChanges = one transaction: INSERT order + items, UPDATE ticket_types ... WHERE xmin = ...
        await _db.SaveChangesAsync(cancellationToken);

        return Result<OrderDto>.Success(ToDto(order, evt.Title, ticketTypes.ToDictionary(t => t.Id, t => t.Name)));
    }

    // ===================================================================== Get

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

        var eventTitle = await _db.Events.Where(e => e.Id == order.EventId).Select(e => e.Title).SingleAsync(cancellationToken);
        var ticketTypeIds = order.Items.Select(i => i.TicketTypeId).ToList();
        var names = await _db.TicketTypes
            .Where(t => ticketTypeIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.Name, cancellationToken);

        return Result<OrderDto>.Success(ToDto(order, eventTitle, names));
    }

    // ===================================================================== Cancel

    public async Task<Result<bool>> CancelAsync(Guid userId, Guid orderId, CancellationToken cancellationToken = default)
    {
        // Releasing seats updates the same ticket_types rows buyers are fighting over,
        // so it uses the same optimistic retry loop as ReserveAsync.
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                return await TryCancelOnceAsync(userId, orderId, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                _logger.LogInformation(
                    "Cancel conflict for order {OrderId}, attempt {Attempt}/{MaxAttempts}; retrying",
                    orderId, attempt, MaxAttempts);
                _db.ChangeTracker.Clear();

                if (attempt < MaxAttempts)
                {
                    await BackoffAsync(attempt, cancellationToken);
                }
            }
        }

        return Result<bool>.Failure(ErrorType.Conflict, "Too many people are buying right now, please try again.");
    }

    private async Task<Result<bool>> TryCancelOnceAsync(Guid userId, Guid orderId, CancellationToken cancellationToken)
    {
        var order = await _db.Orders
            .Include(o => o.Items)
            .SingleOrDefaultAsync(o => o.Id == orderId && o.UserId == userId, cancellationToken);

        if (order is null)
        {
            return Result<bool>.Failure(ErrorType.NotFound, OrderNotFound);
        }

        if (order.Status != OrderStatus.Pending)
        {
            return Result<bool>.Failure(ErrorType.Conflict, $"Only pending orders can be cancelled (this one is {order.Status}).");
        }

        var ticketTypeIds = order.Items.Select(i => i.TicketTypeId).ToList();
        var ticketTypes = await _db.TicketTypes
            .Where(t => ticketTypeIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, cancellationToken);

        order.Cancel(DateTime.UtcNow);
        foreach (var item in order.Items)
        {
            ticketTypes[item.TicketTypeId].Release(item.Quantity); // seats go back on sale
        }

        await _db.SaveChangesAsync(cancellationToken);
        return Result<bool>.Success(true);
    }

    // ===================================================================== helpers

    /// <summary>
    /// Wait a little before retrying: 10-50 ms times the attempt number. The random
    /// part ("jitter") stops all the losers from retrying at the same instant and
    /// colliding again; multiplying by the attempt backs off more each time.
    /// </summary>
    private static Task BackoffAsync(int attempt, CancellationToken cancellationToken) =>
        Task.Delay(Random.Shared.Next(10, 51) * attempt, cancellationToken);

    private static OrderDto ToDto(Order order, string eventTitle, IReadOnlyDictionary<Guid, string> ticketTypeNames) =>
        new(order.Id, order.EventId, eventTitle, order.Status, order.TotalLkr, order.CreatedAt, order.ExpiresAt,
            order.Items.Select(i => new OrderItemDto(
                i.TicketTypeId,
                ticketTypeNames.TryGetValue(i.TicketTypeId, out var name) ? name : string.Empty,
                i.Quantity, i.UnitPriceLkr, i.LineTotalLkr)).ToList());
}
