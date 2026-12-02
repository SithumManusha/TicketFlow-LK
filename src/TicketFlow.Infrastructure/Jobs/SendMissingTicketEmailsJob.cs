using Microsoft.EntityFrameworkCore;
using TicketFlow.Application.Abstractions;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.Jobs;

/// <summary>
/// RECURRING JOB (every 5 minutes), the safety net of our "outbox-lite":
/// the tickets email is queued right AFTER the payment is committed. If the server
/// crashed in the tiny gap between "commit" and "queue", the email would never be
/// queued. This job finds paid orders older than 2 minutes without a tickets email
/// and queues them. (Queueing twice is harmless: SendTicketEmailJob sends once.)
/// </summary>
public sealed class SendMissingTicketEmailsJob
{
    private readonly AppDbContext _db;
    private readonly IBackgroundJobs _jobs;

    public SendMissingTicketEmailsJob(AppDbContext db, IBackgroundJobs jobs)
    {
        _db = db;
        _jobs = jobs;
    }

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var olderThan = DateTime.UtcNow.AddMinutes(-2);
        var orderIds = await _db.Orders.AsNoTracking()
            .Where(o => o.Status == OrderStatus.Paid && o.TicketsEmailedAt == null && o.PaidAt < olderThan)
            .Select(o => o.Id)
            .Take(100)
            .ToListAsync(cancellationToken);

        foreach (var orderId in orderIds)
        {
            _jobs.EnqueueTicketEmail(orderId);
        }

        return orderIds.Count;
    }
}
