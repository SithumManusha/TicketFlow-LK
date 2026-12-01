using Microsoft.EntityFrameworkCore;
using TicketFlow.Application.Common;
using TicketFlow.Application.Events;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.Events;

/// <summary>
/// Public event browsing. Everything here is read-only, so we use AsNoTracking()
/// and project directly into DTOs: EF then generates a single, lean SQL query.
/// </summary>
public sealed class EventCatalogService : IEventCatalogService
{
    private const int MaxPageSize = 50;

    private readonly AppDbContext _db;

    public EventCatalogService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<PagedResult<EventSummaryDto>> SearchAsync(EventSearchQuery query, CancellationToken cancellationToken = default)
    {
        // Keep paging values sane: page >= 1, pageSize between 1 and 50.
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, MaxPageSize);

        // Build the query step by step. Nothing runs in the database until ToListAsync/CountAsync.
        var events = _db.Events.AsNoTracking().Where(e => e.Status == EventStatus.Published);

        // Default: only upcoming events, unless the caller chose a "from" date.
        var from = query.From is { } f ? ToUtc(f) : DateTime.UtcNow;
        events = events.Where(e => e.StartsAt >= from);

        if (query.To is { } to)
        {
            var toUtc = ToUtc(to);
            events = events.Where(e => e.StartsAt <= toUtc);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            // ILIKE = PostgreSQL's case-insensitive LIKE. We escape %, _ and \ so the
            // user's text is matched literally (searching "50%" shouldn't mean "50 + anything").
            var pattern = $"%{EscapeLike(query.Search.Trim())}%";
            events = events.Where(e =>
                EF.Functions.ILike(e.Title, pattern) ||
                EF.Functions.ILike(e.Venue, pattern) ||
                EF.Functions.ILike(e.City, pattern));
        }

        if (!string.IsNullOrWhiteSpace(query.City))
        {
            var city = query.City.Trim().ToLower();
            events = events.Where(e => e.City.ToLower() == city);
        }

        if (query.CategoryId is { } categoryId)
        {
            events = events.Where(e => e.CategoryId == categoryId);
        }

        // Count all matches (for TotalCount/TotalPages), then fetch just this page.
        var totalCount = await events.CountAsync(cancellationToken);

        var items = await events
            .OrderBy(e => e.StartsAt)
            .ThenBy(e => e.Id) // stable order when two events start at the same time
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ProjectToSummary(_db)
            .ToListAsync(cancellationToken);

        return new PagedResult<EventSummaryDto>(items, page, pageSize, totalCount);
    }

    public async Task<Result<EventDetailDto>> GetPublishedAsync(Guid eventId, CancellationToken cancellationToken = default)
    {
        var evt = await _db.Events
            .AsNoTracking()
            .Include(e => e.TicketTypes)
            .SingleOrDefaultAsync(e => e.Id == eventId && e.Status == EventStatus.Published, cancellationToken);

        if (evt is null)
        {
            // Drafts and cancelled events look exactly like unknown ids to the public.
            return Result<EventDetailDto>.Failure(ErrorType.NotFound, "Event not found.");
        }

        var categoryName = await _db.Categories
            .Where(c => c.Id == evt.CategoryId)
            .Select(c => c.Name)
            .SingleAsync(cancellationToken);

        return Result<EventDetailDto>.Success(evt.ToDetailDto(categoryName));
    }

    private static string EscapeLike(string text) =>
        text.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    private static DateTime ToUtc(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime();
}
