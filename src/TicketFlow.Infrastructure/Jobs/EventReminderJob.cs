using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TicketFlow.Application.Abstractions;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.Jobs;

/// <summary>
/// RECURRING JOB (every hour): "Your event is tomorrow" email for paid orders whose
/// event starts in 23-25 hours. The 2-hour window means an hourly job never misses
/// an event; ReminderSentAt (claimed atomically, like the tickets email) makes sure
/// each order gets the reminder only once.
/// </summary>
public sealed class EventReminderJob
{
    private const int BatchSize = 200;

    private readonly AppDbContext _db;
    private readonly IEmailSender _email;
    private readonly ILogger<EventReminderJob> _logger;

    public EventReminderJob(AppDbContext db, IEmailSender email, ILogger<EventReminderJob> logger)
    {
        _db = db;
        _email = email;
        _logger = logger;
    }

    /// <returns>How many reminders were sent.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var windowStart = now.AddHours(23);
        var windowEnd = now.AddHours(25);

        var due = await (
            from o in _db.Orders.AsNoTracking()
            join e in _db.Events on o.EventId equals e.Id
            join u in _db.Users on o.UserId equals u.Id
            where o.Status == OrderStatus.Paid && o.ReminderSentAt == null
                  && e.Status == EventStatus.Published && e.StartsAt >= windowStart && e.StartsAt <= windowEnd
            select new { OrderId = o.Id, u.Email, u.FullName, e.Title, e.Venue, e.City })
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var sent = 0;
        foreach (var reminder in due)
        {
            // Claim first (atomic): if another run already took it, skip.
            var claimed = await _db.Orders
                .Where(o => o.Id == reminder.OrderId && o.ReminderSentAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.ReminderSentAt, DateTime.UtcNow), cancellationToken);
            if (claimed == 0)
            {
                continue;
            }

            try
            {
                var html =
                    $"<p>Hi {WebUtility.HtmlEncode(reminder.FullName)},</p>" +
                    $"<p>A friendly reminder: <b>{WebUtility.HtmlEncode(reminder.Title)}</b> is tomorrow at " +
                    $"{WebUtility.HtmlEncode(reminder.Venue)}, {WebUtility.HtmlEncode(reminder.City)}.</p>" +
                    "<p>Have your QR code ready (My tickets, or the PDF we emailed you). See you there!</p>";

                await _email.SendAsync(reminder.Email!, $"Tomorrow: {reminder.Title}", html, cancellationToken);
                sent++;
            }
            catch (Exception ex)
            {
                // Un-claim so the next hourly run tries again (still inside the window).
                await _db.Orders.Where(o => o.Id == reminder.OrderId)
                    .ExecuteUpdateAsync(s => s.SetProperty(o => o.ReminderSentAt, (DateTime?)null), CancellationToken.None);
                _logger.LogWarning(ex, "Reminder for order {OrderId} failed; will retry next run", reminder.OrderId);
            }
        }

        if (sent > 0)
        {
            _logger.LogInformation("Sent {Count} event reminders", sent);
        }

        return sent;
    }
}
