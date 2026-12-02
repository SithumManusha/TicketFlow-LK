using TicketFlow.Infrastructure.Promotions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TicketFlow.Application.Abstractions;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.Infrastructure.Realtime;

namespace TicketFlow.Infrastructure.Jobs;

/// <summary>
/// RECURRING JOB (every minute): finds Pending orders whose seat hold has run out,
/// marks them Expired and puts their seats back on sale.
///
/// Safe to run twice at the same time (e.g. two servers): releasing seats updates
/// ticket_types, which has the xmin concurrency check. If two runs expire the same
/// order, the second one's UPDATE fails, it retries, reloads the order, sees it is
/// already Expired and skips it. So seats are never released twice.
/// </summary>
public sealed class ReleaseExpiredHoldsJob
{
    /// <summary>Orders handled per run, so one run never takes too long.</summary>
    public const int BatchSize = 100;

    private readonly AppDbContext _db;
    private readonly IPaymentGateway _payments;
    private readonly SeatAvailabilityPublisher _seats;
    private readonly ILogger<ReleaseExpiredHoldsJob> _logger;

    public ReleaseExpiredHoldsJob(AppDbContext db, IPaymentGateway payments, SeatAvailabilityPublisher seats, ILogger<ReleaseExpiredHoldsJob> logger)
    {
        _db = db;
        _payments = payments;
        _seats = seats;
        _logger = logger;
    }

    /// <returns>How many orders were expired.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var candidates = await _db.Orders
            .AsNoTracking()
            .Where(o => o.Status == OrderStatus.Pending && o.ExpiresAt < now)
            .OrderBy(o => o.ExpiresAt)
            .Select(o => o.Id)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var expired = 0;
        foreach (var orderId in candidates)
        {
            var (done, sessionId, ticketTypeIds) = await OptimisticRetry.ExecuteAsync(
                _db, _logger, $"Expire order {orderId}",
                attempt: () => TryExpireOnceAsync(orderId, cancellationToken),
                onGiveUp: () => (false, null, new List<Guid>()), // next minute's run will try again
                cancellationToken);
            _db.ChangeTracker.Clear();

            if (!done)
            {
                continue;
            }

            expired++;
            await _seats.PublishAsync(ticketTypeIds, cancellationToken);

            // Close the Stripe payment page too, so nobody pays for released seats.
            // (If it was paid at the last second, the webhook re-holds or refunds.)
            if (sessionId is not null && _payments.IsConfigured)
            {
                try
                {
                    await _payments.ExpireCheckoutSessionAsync(sessionId, cancellationToken);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not expire Stripe session {SessionId} for expired order {OrderId}", sessionId, orderId);
                }
            }
        }

        if (expired > 0)
        {
            _logger.LogInformation("Released seats of {Count} expired orders", expired);
        }

        return expired;
    }

    private async Task<(bool Done, string? SessionId, List<Guid> TicketTypeIds)> TryExpireOnceAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var order = await _db.Orders.Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == orderId, cancellationToken);

        // Someone else (another job run, a payment, a cancel) got there first.
        if (order is null || order.Status != OrderStatus.Pending || order.ExpiresAt >= now)
        {
            return (false, null, new List<Guid>());
        }

        var ids = order.Items.Select(i => i.TicketTypeId).ToList();
        var ticketTypes = await _db.TicketTypes.Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, cancellationToken);

        order.Expire(now);
        await PromoCodeUsage.ReleaseAsync(_db, order, cancellationToken); // promo use comes back
        foreach (var item in order.Items)
        {
            ticketTypes[item.TicketTypeId].Release(item.Quantity);
        }

        await _db.SaveChangesAsync(cancellationToken); // xmin check on ticket_types
        return (true, order.StripeSessionId, ids);
    }
}
