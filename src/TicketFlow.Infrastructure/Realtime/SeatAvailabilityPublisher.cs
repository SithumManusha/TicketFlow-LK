using Microsoft.EntityFrameworkCore;
using TicketFlow.Application.Abstractions;
using TicketFlow.Domain.Enums;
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
    private readonly IBackgroundJobs _jobs;

    public SeatAvailabilityPublisher(AppDbContext db, IRealtimeNotifier notifier, IBackgroundJobs jobs)
    {
        _db = db;
        _notifier = notifier;
        _jobs = jobs;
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

        // WAITLIST: this class runs after EVERY saved seat change (reserve, cancel, payment,
        // expiry, webhook), so it's the one place that notices "seats came back" or "an offer
        // was paid / ran out". If anyone is queueing for these ticket types, queue a
        // ProcessWaitlistJob run. The job decides what (if anything) to do, and running it
        // when nothing changed is harmless.
        var withQueue = await _db.WaitlistEntries
            .AsNoTracking()
            .Where(w => ids.Contains(w.TicketTypeId) && (w.Status == WaitlistStatus.Waiting || w.Status == WaitlistStatus.Offered))
            .Select(w => w.TicketTypeId)
            .Distinct()
            .ToListAsync(cancellationToken);
        foreach (var ticketTypeId in withQueue)
        {
            _jobs.EnqueueWaitlist(ticketTypeId);
        }
    }
}
