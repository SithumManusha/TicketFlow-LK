using TicketFlow.Application.Common;

namespace TicketFlow.Application.Events;

/// <summary>
/// Query-string parameters of GET /api/events, e.g.
/// /api/events?search=jazz&amp;city=Colombo&amp;categoryId=1&amp;page=2&amp;pageSize=12
/// All are optional.
/// </summary>
public sealed class EventSearchQuery
{
    /// <summary>Text to look for in the title, venue or city (case-insensitive).</summary>
    public string? Search { get; init; }

    /// <summary>Exact city name (case-insensitive), e.g. "kandy".</summary>
    public string? City { get; init; }

    public int? CategoryId { get; init; }

    /// <summary>Only events starting on/after this UTC time. Default: now (upcoming events only).</summary>
    public DateTime? From { get; init; }

    /// <summary>Only events starting on/before this UTC time.</summary>
    public DateTime? To { get; init; }

    /// <summary>1-based page number.</summary>
    public int Page { get; init; } = 1;

    /// <summary>Items per page (1-50, default 12).</summary>
    public int PageSize { get; init; } = 12;
}

/// <summary>Public, read-only event catalogue (no login needed).</summary>
public interface IEventCatalogService
{
    /// <summary>Published events matching the filters, one page at a time.</summary>
    Task<PagedResult<EventSummaryDto>> SearchAsync(EventSearchQuery query, CancellationToken cancellationToken = default);

    /// <summary>A published event with its ticket types; NotFound for drafts, cancelled or unknown ids.</summary>
    Task<Result<EventDetailDto>> GetPublishedAsync(Guid eventId, CancellationToken cancellationToken = default);
}
