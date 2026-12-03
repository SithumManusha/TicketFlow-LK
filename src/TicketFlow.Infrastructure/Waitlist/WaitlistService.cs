using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TicketFlow.Application.Common;
using TicketFlow.Application.Waitlist;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.Infrastructure.Persistence.Configurations;

namespace TicketFlow.Infrastructure.Waitlist;

/// <summary>
/// Joining, viewing and leaving the waitlist. The offers themselves are made by
/// ProcessWaitlistJob when seats free up.
/// </summary>
public sealed class WaitlistService : IWaitlistService
{
    private const string AlreadyInLine = "You are already on the waitlist for this ticket type.";

    private readonly AppDbContext _db;
    private readonly IValidator<JoinWaitlistRequest> _validator;

    public WaitlistService(AppDbContext db, IValidator<JoinWaitlistRequest> validator)
    {
        _db = db;
        _validator = validator;
    }

    public async Task<Result<WaitlistEntryDto>> JoinAsync(Guid userId, Guid eventId, JoinWaitlistRequest request, CancellationToken cancellationToken = default)
    {
        var validation = await _validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result<WaitlistEntryDto>.Invalid(validation);
        }

        var now = DateTime.UtcNow;
        var ticketType = await _db.TicketTypes.AsNoTracking()
            .SingleOrDefaultAsync(t => t.Id == request.TicketTypeId && t.EventId == eventId, cancellationToken);
        var evt = await _db.Events.AsNoTracking().SingleOrDefaultAsync(e => e.Id == eventId, cancellationToken);
        if (ticketType is null || evt is null || evt.Status != EventStatus.Published)
        {
            return Result<WaitlistEntryDto>.Failure(ErrorType.NotFound, "Ticket type not found.");
        }

        if (evt.StartsAt <= now)
        {
            return Result<WaitlistEntryDto>.Failure(ErrorType.Conflict, "This event has already started.");
        }

        // The waitlist is only for when you CAN'T just buy: if the seats are there, book them.
        if (ticketType.Available >= request.Quantity)
        {
            return Result<WaitlistEntryDto>.Failure(ErrorType.Conflict,
                $"There are still {ticketType.Available} seat(s) left. Book them directly instead of waiting.");
        }

        if (await _db.WaitlistEntries.AnyAsync(w => w.TicketTypeId == ticketType.Id && w.UserId == userId
                && (w.Status == WaitlistStatus.Waiting || w.Status == WaitlistStatus.Offered), cancellationToken))
        {
            return Result<WaitlistEntryDto>.Failure(ErrorType.Conflict, AlreadyInLine);
        }

        var entry = WaitlistEntry.Join(eventId, ticketType.Id, userId, request.Quantity, now);
        _db.WaitlistEntries.Add(entry);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: WaitlistEntryConfiguration.OneActivePerUserIndex
        })
        {
            // Double click: the other request joined first (the database index caught it).
            _db.ChangeTracker.Clear();
            return Result<WaitlistEntryDto>.Failure(ErrorType.Conflict, AlreadyInLine);
        }

        var mine = await ListMineAsync(userId, cancellationToken);
        return Result<WaitlistEntryDto>.Success(mine.Single(e => e.Id == entry.Id));
    }

    public async Task<IReadOnlyList<WaitlistEntryDto>> ListMineAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var rows = await (
            from w in _db.WaitlistEntries.AsNoTracking()
            join e in _db.Events on w.EventId equals e.Id
            join t in _db.TicketTypes on w.TicketTypeId equals t.Id
            where w.UserId == userId
            orderby w.CreatedAt descending
            select new
            {
                Entry = w,
                e.Title,
                e.StartsAt,
                TicketTypeName = t.Name,
                // Place in line = waiting entries of the same type that joined before me, + 1.
                // (CreatedAt has microsecond precision, so two people joining at the exact same tick is not a practical concern.)
                Ahead = _db.WaitlistEntries.Count(o => o.TicketTypeId == w.TicketTypeId && o.Status == WaitlistStatus.Waiting
                    && o.CreatedAt < w.CreatedAt),
                OrderStatus = _db.Orders.Where(o => o.Id == w.OfferOrderId).Select(o => (OrderStatus?)o.Status).FirstOrDefault(),
            }).ToListAsync(cancellationToken);

        return rows.Select(r =>
        {
            var w = r.Entry;
            // The job tidies offers when seats change; until then, show what really happened.
            var status = w.Status;
            if (status == WaitlistStatus.Offered)
            {
                if (r.OrderStatus == OrderStatus.Paid)
                {
                    status = WaitlistStatus.Accepted;
                }
                else if (r.OrderStatus is not OrderStatus.Pending || w.OfferExpiresAt <= now)
                {
                    status = r.OrderStatus is OrderStatus.Cancelled ? WaitlistStatus.Cancelled : WaitlistStatus.Expired;
                }
            }

            return new WaitlistEntryDto(
                w.Id, w.EventId, r.Title, r.StartsAt, w.TicketTypeId, r.TicketTypeName, w.Quantity, status,
                status == WaitlistStatus.Waiting ? r.Ahead + 1 : null,
                w.CreatedAt,
                status == WaitlistStatus.Offered ? w.OfferOrderId : null,
                status == WaitlistStatus.Offered ? w.OfferExpiresAt : null);
        }).ToList();
    }

    public async Task<Result<bool>> LeaveAsync(Guid userId, Guid entryId, CancellationToken cancellationToken = default)
    {
        var entry = await _db.WaitlistEntries.SingleOrDefaultAsync(w => w.Id == entryId && w.UserId == userId, cancellationToken);
        if (entry is null)
        {
            return Result<bool>.Failure(ErrorType.NotFound, "Waitlist entry not found.");
        }

        if (entry.Status != WaitlistStatus.Waiting)
        {
            return Result<bool>.Failure(ErrorType.Conflict, entry.Status == WaitlistStatus.Offered
                ? "Seats are already held for you. Cancel that order if you don't want them."
                : $"This waitlist entry is already {entry.Status}.");
        }

        entry.Cancel();
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The job made an offer at this exact moment.
            return Result<bool>.Failure(ErrorType.Conflict, "Seats were just offered to you. Check your waitlist.");
        }

        return Result<bool>.Success(true);
    }
}
