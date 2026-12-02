namespace TicketFlow.Application.Abstractions;

/// <summary>
/// Queues work to run in the background (Hangfire), so the HTTP request or webhook
/// that triggered it can answer quickly and the work is retried if it fails.
/// </summary>
public interface IBackgroundJobs
{
    /// <summary>Email the tickets PDF for a paid order (safe to queue twice: it sends once).</summary>
    void EnqueueTicketEmail(Guid orderId);
}
