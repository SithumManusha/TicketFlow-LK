using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TicketFlow.Application.Common;
using TicketFlow.Application.Events;
using TicketFlow.Infrastructure.Events;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.Caching;

/// <summary>Cache lifetimes ("Caching" config section).</summary>
public sealed class CachingOptions
{
    public const string SectionName = "Caching";

    /// <summary>Turn the catalogue cache off completely (e.g. to compare in a load test).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How long one page of GET /api/events stays cached.</summary>
    public int EventListSeconds { get; set; } = 45;

    /// <summary>How long the static part of GET /api/events/{id} stays cached.</summary>
    public int EventDetailSeconds { get; set; } = 60;
}

/// <summary>
/// Puts a cache in front of the public event catalogue (a "decorator": same interface,
/// wraps the real EventCatalogService).
///
/// What is cached: everything that only changes when an organizer edits the event
/// (title, venue, dates, prices, image, which events match a search).
/// What is NEVER served from the cache: seat numbers. They change with every booking,
/// so after a cache hit we read the current seat counts with one small, indexed query
/// and put them into the cached copy before returning it.
/// </summary>
public sealed class CachedEventCatalogService : IEventCatalogService
{
    private readonly EventCatalogService _inner;
    private readonly CatalogCache _cache;
    private readonly AppDbContext _db;
    private readonly CachingOptions _options;

    public CachedEventCatalogService(EventCatalogService inner, CatalogCache cache, AppDbContext db, IOptions<CachingOptions> options)
    {
        _inner = inner;
        _cache = cache;
        _db = db;
        _options = options.Value;
    }

    public async Task<PagedResult<EventSummaryDto>> SearchAsync(EventSearchQuery query, CancellationToken cancellationToken = default)
    {
        var version = await _cache.GetVersionAsync(cancellationToken);
        if (version is null)
        {
            return await _inner.SearchAsync(query, cancellationToken); // cache unavailable
        }

        // The key contains EVERY query parameter (normalised) + the catalog version.
        var key = $"ticketflow:events:list:v={version}:{KeyFor(query)}";
        var cached = await _cache.GetAsync<PagedResult<EventSummaryDto>>(key, "event-list", cancellationToken);
        if (cached is null)
        {
            var fresh = await _inner.SearchAsync(query, cancellationToken);
            await _cache.SetAsync(key, fresh, TimeSpan.FromSeconds(_options.EventListSeconds), cancellationToken);
            return fresh;
        }

        // Seats left: always live.
        var ids = cached.Items.Select(e => e.Id).ToList();
        var seats = await _db.TicketTypes.AsNoTracking()
            .Where(t => ids.Contains(t.EventId))
            .GroupBy(t => t.EventId)
            .Select(g => new { EventId = g.Key, Left = g.Sum(t => t.Capacity - t.Sold - t.Held) })
            .ToDictionaryAsync(x => x.EventId, x => x.Left, cancellationToken);

        var items = cached.Items.Select(e => e with { SeatsLeft = seats.GetValueOrDefault(e.Id) }).ToList();
        return cached with { Items = items };
    }

    public async Task<Result<EventDetailDto>> GetPublishedAsync(Guid eventId, CancellationToken cancellationToken = default)
    {
        var version = await _cache.GetVersionAsync(cancellationToken);
        if (version is null)
        {
            return await _inner.GetPublishedAsync(eventId, cancellationToken);
        }

        var key = $"ticketflow:events:detail:v={version}:{eventId}";
        var cached = await _cache.GetAsync<EventDetailDto>(key, "event-detail", cancellationToken);
        if (cached is null)
        {
            var fresh = await _inner.GetPublishedAsync(eventId, cancellationToken);
            if (fresh.Succeeded)
            {
                await _cache.SetAsync(key, fresh.Value!, TimeSpan.FromSeconds(_options.EventDetailSeconds), cancellationToken);
            }

            return fresh;
        }

        // Sold / held / available per ticket type: always live.
        var live = await _db.TicketTypes.AsNoTracking()
            .Where(t => t.EventId == eventId)
            .Select(t => new { t.Id, t.Sold, t.Held, Available = t.Capacity - t.Sold - t.Held })
            .ToDictionaryAsync(t => t.Id, cancellationToken);

        var ticketTypes = cached.TicketTypes
            .Select(t => live.TryGetValue(t.Id, out var n) ? t with { Sold = n.Sold, Held = n.Held, Available = n.Available } : t)
            .ToList();
        return Result<EventDetailDto>.Success(cached with { TicketTypes = ticketTypes });
    }

    /// <summary>A short, stable key for a search: SHA-256 of all the normalised parameters.</summary>
    private static string KeyFor(EventSearchQuery q)
    {
        // "from" missing means "from now": keep it as the word "now" so the key doesn't
        // change every millisecond. (Within the 45 s lifetime that is close enough.)
        var text = string.Join('|',
            q.Search?.Trim().ToLowerInvariant() ?? "",
            q.City?.Trim().ToLowerInvariant() ?? "",
            q.CategoryId?.ToString() ?? "",
            q.From?.ToUniversalTime().ToString("O") ?? "now",
            q.To?.ToUniversalTime().ToString("O") ?? "",
            Math.Max(1, q.Page),
            Math.Clamp(q.PageSize, 1, 50));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..24].ToLowerInvariant();
    }
}
