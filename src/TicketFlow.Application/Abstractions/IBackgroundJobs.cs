namespace TicketFlow.Application.Abstractions;

/// <summary>
/// Queues work to run in the background (Hangfire), so the HTTP request or webhook
/// that triggered it can answer quickly and the work is retried if it fails.
/// </summary>
public interface IBackgroundJobs
{
    /// <summary>Email the tickets PDF for a paid order (safe to queue twice: it sends once).</summary>
    void EnqueueTicketEmail(Guid orderId);

    /// <summary>
    /// Seats of this ticket type came back (cancel / expiry): offer them to the
    /// waitlist, first come first served (safe to queue many times: see ProcessWaitlistJob).
    /// </summary>
    void EnqueueWaitlist(Guid ticketTypeId);
}
