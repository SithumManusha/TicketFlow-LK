using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using TicketFlow.Domain.Entities;

namespace TicketFlow.Infrastructure.Caching;

/// <summary>
/// Watches every SaveChanges. If it changed something the public catalogue shows (an
/// event, its ticket types' name/price/capacity, a category), the catalog cache
/// version is bumped AFTER the save succeeded, so visitors see the change at once.
///
/// Doing this in ONE place (an EF Core "interceptor") instead of in every service
/// method means a new feature that edits events can't forget to invalidate the cache.
///
/// Seat counters (TicketType.Sold / Held) change on every booking. Those changes are
/// ignored here: the cache never serves seat numbers anyway (CachedEventCatalogService
/// always reads them live), so bookings never flush the cache.
/// </summary>
public sealed class CatalogChangeInterceptor : SaveChangesInterceptor
{
    private static readonly HashSet<string> SeatCounterProperties = new() { nameof(TicketType.Sold), nameof(TicketType.Held), nameof(TicketType.Version) };

    // Remembers, per DbContext, that the save in progress touches the catalogue.
    private readonly ConditionalWeakTable<DbContext, object> _pending = new();
    private readonly CatalogCache _cache;

    public CatalogChangeInterceptor(CatalogCache cache)
    {
        _cache = cache;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Remember(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Remember(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } context && _pending.Remove(context))
        {
            await _cache.BumpVersionAsync(cancellationToken);
        }

        return await base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        if (eventData.Context is { } context && _pending.Remove(context))
        {
            _cache.BumpVersionAsync().GetAwaiter().GetResult();
        }

        return base.SavedChanges(eventData, result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        if (eventData.Context is { } context) _pending.Remove(context);
        base.SaveChangesFailed(eventData);
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } context) _pending.Remove(context);
        return base.SaveChangesFailedAsync(eventData, cancellationToken);
    }

    private void Remember(DbContext? context)
    {
        if (context is not null && TouchesCatalog(context))
        {
            _pending.AddOrUpdate(context, new object());
        }
    }

    private static bool TouchesCatalog(DbContext context) =>
        context.ChangeTracker.Entries().Any(entry =>
            entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted &&
            entry.Entity switch
            {
                Event or Category => true,
                // A ticket type added/removed, or its name/price/capacity edited. NOT a booking.
                TicketType => entry.State != EntityState.Modified ||
                              entry.Properties.Any(p => p.IsModified && !SeatCounterProperties.Contains(p.Metadata.Name)),
                _ => false
            });
}
