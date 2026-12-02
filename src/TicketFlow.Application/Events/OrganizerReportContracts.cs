using TicketFlow.Application.Common;

namespace TicketFlow.Application.Events;

// Shapes for the organizer's sales dashboard and attendee list.

/// <summary>Numbers for one ticket type.</summary>
public sealed record TicketTypeStatsDto(
    Guid Id, string Name, decimal PriceLkr, int Capacity, int Sold, int Held, int Available, decimal RevenueLkr);

/// <summary>Tickets sold and money taken on one day (Sri Lanka calendar day).</summary>
public sealed record DailySalesDto(DateOnly Date, int Tickets, decimal RevenueLkr);

/// <summary>Everything on the organizer's dashboard for one event.</summary>
/// <param name="SalesPerDay">The last 30 days, oldest first, with zero-days included.</param>
public sealed record EventStatsDto(
    Guid EventId, string Title, int Capacity, int TicketsSold, int TicketsHeld, int Available,
    decimal RevenueLkr, int CheckedIn, IReadOnlyList<TicketTypeStatsDto> TicketTypes, IReadOnlyList<DailySalesDto> SalesPerDay);

/// <summary>One ticket holder (one row per ticket).</summary>
public sealed record AttendeeDto(
    Guid TicketId, string HolderName, string Email, string TicketType, Guid OrderId, DateTime? PaidAt, DateTime? CheckedInAt);

/// <summary>Query string of GET .../attendees.</summary>
public sealed class AttendeeQuery
{
    /// <summary>Part of the holder's name or email (case-insensitive).</summary>
    public string? Search { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 25;
}

/// <summary>A CSV download: the file name and the rows, read from the database one by one.</summary>
public sealed record AttendeeExport(string FileName, IAsyncEnumerable<AttendeeDto> Rows);

/// <summary>Reports for an organizer's own event (someone else's event -> NotFound).</summary>
public interface IOrganizerReportService
{
    Task<Result<EventStatsDto>> GetStatsAsync(Guid organizerId, Guid eventId, CancellationToken cancellationToken = default);

    Task<Result<PagedResult<AttendeeDto>>> GetAttendeesAsync(Guid organizerId, Guid eventId, AttendeeQuery query, CancellationToken cancellationToken = default);

    Task<Result<AttendeeExport>> GetAttendeeExportAsync(Guid organizerId, Guid eventId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Turns individual payments into a "sales per day" series for a chart.
/// Kept separate (and pure) so the date maths can be unit-tested.
/// </summary>
public static class SalesSeries
{
    /// <summary>Sri Lanka is UTC+05:30 all year (no daylight saving).</summary>
    public static readonly TimeSpan SriLankaOffset = TimeSpan.FromHours(5.5);

    public static IReadOnlyList<DailySalesDto> Build(
        IEnumerable<(DateTime PaidAtUtc, int Tickets, decimal RevenueLkr)> payments, DateTime nowUtc, int days = 30)
    {
        var today = DateOnly.FromDateTime(nowUtc + SriLankaOffset);
        var firstDay = today.AddDays(-(days - 1));

        // Sum per Sri Lanka calendar day.
        var totals = payments
            .Select(p => (Day: DateOnly.FromDateTime(p.PaidAtUtc + SriLankaOffset), p.Tickets, p.RevenueLkr))
            .Where(p => p.Day >= firstDay && p.Day <= today)
            .GroupBy(p => p.Day)
            .ToDictionary(g => g.Key, g => (Tickets: g.Sum(x => x.Tickets), Revenue: g.Sum(x => x.RevenueLkr)));

        // Every day in the range, including days without sales (a chart needs them as 0).
        return Enumerable.Range(0, days)
            .Select(i => firstDay.AddDays(i))
            .Select(day => totals.TryGetValue(day, out var t)
                ? new DailySalesDto(day, t.Tickets, t.Revenue)
                : new DailySalesDto(day, 0, 0m))
            .ToList();
    }

    /// <summary>UTC moment when the first day of the range starts in Sri Lanka (for the database filter).</summary>
    public static DateTime RangeStartUtc(DateTime nowUtc, int days = 30)
    {
        var firstDay = DateOnly.FromDateTime(nowUtc + SriLankaOffset).AddDays(-(days - 1));
        return DateTime.SpecifyKind(firstDay.ToDateTime(TimeOnly.MinValue) - SriLankaOffset, DateTimeKind.Utc);
    }
}
