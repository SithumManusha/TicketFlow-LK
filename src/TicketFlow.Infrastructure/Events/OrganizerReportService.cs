using Microsoft.EntityFrameworkCore;
using TicketFlow.Application.Common;
using TicketFlow.Application.Events;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.Events;

/// <summary>
/// Sales dashboard and attendee list for organizers. Read-only, so everything is
/// AsNoTracking and as much as possible is calculated by PostgreSQL (SUM, COUNT,
/// GROUP BY) instead of loading rows into memory.
/// </summary>
public sealed class OrganizerReportService : IOrganizerReportService
{
    private const string EventNotFound = "Event not found.";
    private const int MaxPageSize = 100;

    private readonly AppDbContext _db;

    public OrganizerReportService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<Result<EventStatsDto>> GetStatsAsync(Guid organizerId, Guid eventId, CancellationToken cancellationToken = default)
    {
        var title = await OwnedEventTitleAsync(organizerId, eventId, cancellationToken);
        if (title is null)
        {
            return Result<EventStatsDto>.Failure(ErrorType.NotFound, EventNotFound);
        }

        // Revenue per ticket type = sum of (quantity x price paid) over PAID orders.
        // (Refunded/cancelled orders don't count.)
        var revenueByType = await (
            from item in _db.OrderItems
            join order in _db.Orders on item.OrderId equals order.Id
            where order.EventId == eventId && order.Status == OrderStatus.Paid
            group item by item.TicketTypeId into g
            select new { TicketTypeId = g.Key, Revenue = g.Sum(i => i.Quantity * i.UnitPriceLkr) })
            .ToDictionaryAsync(x => x.TicketTypeId, x => x.Revenue, cancellationToken);

        var ticketTypes = (await _db.TicketTypes.AsNoTracking()
                .Where(t => t.EventId == eventId)
                .OrderBy(t => t.PriceLkr)
                .Select(t => new { t.Id, t.Name, t.PriceLkr, t.Capacity, t.Sold, t.Held })
                .ToListAsync(cancellationToken))
            .Select(t => new TicketTypeStatsDto(t.Id, t.Name, t.PriceLkr, t.Capacity, t.Sold, t.Held,
                t.Capacity - t.Sold - t.Held, revenueByType.GetValueOrDefault(t.Id)))
            .ToList();

        var checkedIn = await _db.CheckIns.CountAsync(c => c.EventId == eventId, cancellationToken);

        // Payments in the chart's 30-day window (one row per paid order).
        var now = DateTime.UtcNow;
        var since = SalesSeries.RangeStartUtc(now);
        var payments = await _db.Orders.AsNoTracking()
            .Where(o => o.EventId == eventId && o.Status == OrderStatus.Paid && o.PaidAt >= since)
            .Select(o => new { PaidAt = o.PaidAt!.Value, Tickets = o.Items.Sum(i => i.Quantity), o.TotalLkr })
            .ToListAsync(cancellationToken);

        var stats = new EventStatsDto(
            eventId,
            title,
            Capacity: ticketTypes.Sum(t => t.Capacity),
            TicketsSold: ticketTypes.Sum(t => t.Sold),
            TicketsHeld: ticketTypes.Sum(t => t.Held),
            Available: ticketTypes.Sum(t => t.Available),
            RevenueLkr: ticketTypes.Sum(t => t.RevenueLkr),
            CheckedIn: checkedIn,
            TicketTypes: ticketTypes,
            SalesPerDay: SalesSeries.Build(payments.Select(p => (p.PaidAt, p.Tickets, p.TotalLkr)), now));

        return Result<EventStatsDto>.Success(stats);
    }

    public async Task<Result<PagedResult<AttendeeDto>>> GetAttendeesAsync(Guid organizerId, Guid eventId, AttendeeQuery query, CancellationToken cancellationToken = default)
    {
        if (await OwnedEventTitleAsync(organizerId, eventId, cancellationToken) is null)
        {
            return Result<PagedResult<AttendeeDto>>.Failure(ErrorType.NotFound, EventNotFound);
        }

        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, MaxPageSize);
        var attendees = AttendeesQuery(eventId, query.Search);

        var total = await attendees.CountAsync(cancellationToken);
        var items = await attendees.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);

        return Result<PagedResult<AttendeeDto>>.Success(new PagedResult<AttendeeDto>(items, page, pageSize, total));
    }

    public async Task<Result<AttendeeExport>> GetAttendeeExportAsync(Guid organizerId, Guid eventId, CancellationToken cancellationToken = default)
    {
        var title = await OwnedEventTitleAsync(organizerId, eventId, cancellationToken);
        if (title is null)
        {
            return Result<AttendeeExport>.Failure(ErrorType.NotFound, EventNotFound);
        }

        // AsAsyncEnumerable STREAMS rows from the database one at a time, so even an
        // event with 50,000 tickets never sits in memory all at once.
        return Result<AttendeeExport>.Success(new AttendeeExport(
            $"{Csv.Slug(title)}-attendees.csv",
            AttendeesQuery(eventId, search: null).AsAsyncEnumerable()));
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>The event's title if this organizer owns it, otherwise null (-> 404, not 403).</summary>
    private Task<string?> OwnedEventTitleAsync(Guid organizerId, Guid eventId, CancellationToken cancellationToken) =>
        _db.Events.AsNoTracking()
            .Where(e => e.Id == eventId && e.OrganizerId == organizerId)
            .Select(e => e.Title)
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>One row per ticket with holder, type, payment and check-in time.</summary>
    private IQueryable<AttendeeDto> AttendeesQuery(Guid eventId, string? search)
    {
        var tickets = _db.Tickets.AsNoTracking().Where(t => t.EventId == eventId);

        var query =
            from t in tickets
            join u in _db.Users on t.UserId equals u.Id
            join tt in _db.TicketTypes on t.TicketTypeId equals tt.Id
            join o in _db.Orders on t.OrderId equals o.Id
            // LEFT JOIN: tickets that haven't been scanned have no check-in row.
            from c in _db.CheckIns.Where(c => c.TicketId == t.Id).DefaultIfEmpty()
            select new { t, u, tt, o, c };

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{search.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_")}%";
            query = query.Where(x => EF.Functions.ILike(x.u.FullName, pattern) || EF.Functions.ILike(x.u.Email!, pattern));
        }

        return query
            .OrderBy(x => x.u.FullName)
            .ThenBy(x => x.t.Id)
            .Select(x => new AttendeeDto(
                x.t.Id, x.u.FullName, x.u.Email!, x.tt.Name, x.o.Id, x.o.PaidAt,
                x.c == null ? null : (DateTime?)x.c.ScannedAt));
    }
}
