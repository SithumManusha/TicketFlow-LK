using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace TicketFlow.Infrastructure.Persistence;

/// <summary>
/// The retry loop for optimistic concurrency, shared by booking, cancelling and
/// the Stripe webhook (everything that changes ticket_types.Held/Sold).
///
/// How it works (see docs/concurrency.md):
///  - An "attempt" loads fresh data, changes it and calls SaveChanges.
///  - If another request changed the same ticket_types row in between, the row's
///    xmin no longer matches and EF throws DbUpdateConcurrencyException. Nothing
///    from that attempt was saved.
///  - We forget everything EF was tracking (stale data), wait a short RANDOM time
///    (so the losers don't all collide again at the same instant) that grows with
///    each attempt, and run the attempt again from scratch.
///  - After MaxAttempts we stop and let the caller return a friendly error.
/// </summary>
internal static class OptimisticRetry
{
    public const int MaxAttempts = 5;

    public static async Task<T> ExecuteAsync<T>(
        AppDbContext db,
        ILogger logger,
        string operation,
        Func<Task<T>> attempt,
        Func<T> onGiveUp,
        CancellationToken cancellationToken)
    {
        for (var attemptNumber = 1; attemptNumber <= MaxAttempts; attemptNumber++)
        {
            try
            {
                return await attempt();
            }
            catch (DbUpdateConcurrencyException)
            {
                logger.LogInformation(
                    "{Operation}: concurrency conflict on attempt {Attempt}/{MaxAttempts}; retrying with fresh data",
                    operation, attemptNumber, MaxAttempts);

                db.ChangeTracker.Clear();
                Observability.TicketFlowMetrics.ReserveConcurrencyRetries.Add(1);

                if (attemptNumber < MaxAttempts)
                {
                    // 10-50 ms, times the attempt number: 1st retry ~30 ms, 4th ~120 ms.
                    await Task.Delay(Random.Shared.Next(10, 51) * attemptNumber, cancellationToken);
                }
            }
        }

        logger.LogWarning("{Operation}: gave up after {MaxAttempts} attempts", operation, MaxAttempts);
        return onGiveUp();
    }
}
