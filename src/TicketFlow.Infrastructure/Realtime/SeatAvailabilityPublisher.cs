using Microsoft.EntityFrameworkCore;
using TicketFlow.Application.Abstractions;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.Realtime;

/// <summary>
/// After seats change (reserve, cancel, payment, expiry) and the change is SAVED,
/// read the current numbers from the database and push them to browsers.
/// Reading fresh values (instead of trusting what one request thinks) means the
/// number shown is always the real one, even when many requests run at once.
/// </summary>
public sealed class SeatAvailabilityPublisher
{
    private readonly AppDbContext _db;
    private readonly IRealtimeNotifier _notifier;

    public SeatAvailabilityPublisher(AppDbContext db, IRealtimeNotifier notifier)
    {
        _db = db;
        _notifier = notifier;
    }

    public async Task PublishAsync(IEnumerable<Guid> ticketTypeIds, CancellationToken cancellationToken = default)
    {
        var ids = ticketTypeIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        var rows = await _db.TicketTypes
            .AsNoTracking()
            .Where(t => ids.Contains(t.Id))
            .Select(t => new { t.EventId, t.Id, Available = t.Capacity - t.Sold - t.Held })
            .ToListAsync(cancellationToken);

        foreach (var row in rows)
        {
            await _notifier.SeatsChangedAsync(row.EventId, row.Id, row.Available, cancellationToken);
        }
    }
}
