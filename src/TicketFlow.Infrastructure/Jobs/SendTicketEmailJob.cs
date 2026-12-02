using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TicketFlow.Application.Abstractions;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.Infrastructure.Tickets;

namespace TicketFlow.Infrastructure.Jobs;

/// <summary>
/// BACKGROUND JOB (queued after a payment): emails the buyer a PDF with one page
/// per ticket, each with its QR code.
///
/// Sends ONCE even if queued twice or run by two workers at the same time:
///  1. "Claim" the order with ONE atomic SQL statement:
///       UPDATE orders SET TicketsEmailedAt = now WHERE Id = ... AND TicketsEmailedAt IS NULL
///     Only one run can change that row; the others see "0 rows" and stop.
///  2. Build the PDF and send the email.
///  3. If sending fails, un-claim (set it back to NULL) and throw, so Hangfire
///     retries the job later and the email still goes out.
/// </summary>
public sealed class SendTicketEmailJob
{
    private readonly AppDbContext _db;
    private readonly IEmailSender _email;
    private readonly IQrCodeRenderer _qr;
    private readonly TicketPdfGenerator _pdf;
    private readonly ILogger<SendTicketEmailJob> _logger;

    public SendTicketEmailJob(AppDbContext db, IEmailSender email, IQrCodeRenderer qr, TicketPdfGenerator pdf, ILogger<SendTicketEmailJob> logger)
    {
        _db = db;
        _email = email;
        _qr = qr;
        _pdf = pdf;
        _logger = logger;
    }

    /// <returns>True if this run sent the email.</returns>
    public async Task<bool> RunAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var claimed = await _db.Orders
            .Where(o => o.Id == orderId && o.Status == OrderStatus.Paid && o.TicketsEmailedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.TicketsEmailedAt, DateTime.UtcNow), cancellationToken);

        if (claimed == 0)
        {
            _logger.LogInformation("Tickets email for order {OrderId}: already sent, or order not paid. Nothing to do.", orderId);
            return false;
        }

        try
        {
            var order = await _db.Orders.AsNoTracking().SingleAsync(o => o.Id == orderId, cancellationToken);
            var buyer = await _db.Users.AsNoTracking().Where(u => u.Id == order.UserId)
                .Select(u => new { u.Email, u.FullName }).SingleAsync(cancellationToken);
            var evt = await _db.Events.AsNoTracking().SingleAsync(e => e.Id == order.EventId, cancellationToken);

            var tickets = await (
                from t in _db.Tickets.AsNoTracking()
                join tt in _db.TicketTypes on t.TicketTypeId equals tt.Id
                where t.OrderId == orderId
                orderby tt.Name, t.IssuedAt
                select new { t.Id, t.Code, TicketType = tt.Name }).ToListAsync(cancellationToken);

            if (tickets.Count == 0)
            {
                _logger.LogWarning("Order {OrderId} is paid but has no tickets; no email sent", orderId);
                return false;
            }

            var pdf = _pdf.Generate(tickets.Select(t => new TicketPdfModel(
                t.Id, evt.Title, evt.StartsAt, evt.Venue, evt.City, t.TicketType, buyer.FullName, orderId, _qr.RenderPng(t.Code))).ToList());

            var html =
                $"<p>Hi {WebUtility.HtmlEncode(buyer.FullName)},</p>" +
                $"<p>Thanks for your order! Your {tickets.Count} ticket{(tickets.Count == 1 ? "" : "s")} for " +
                $"<b>{WebUtility.HtmlEncode(evt.Title)}</b> are attached as a PDF.</p>" +
                $"<p>{WebUtility.HtmlEncode(evt.Venue)}, {WebUtility.HtmlEncode(evt.City)}</p>" +
                "<p>Show the QR code at the entrance (on your phone or printed). You can also find your tickets under <i>My tickets</i>.</p>";

            await _email.SendAsync(buyer.Email!, $"Your tickets: {evt.Title}", html,
                new[] { new EmailAttachment($"TicketFlow-tickets-{orderId.ToString("N")[..8]}.pdf", "application/pdf", pdf) },
                cancellationToken);

            _logger.LogInformation("Tickets email with {Count} tickets sent for order {OrderId}", tickets.Count, orderId);
            return true;
        }
        catch
        {
            // Give the claim back so Hangfire's automatic retry can try again.
            await _db.Orders.Where(o => o.Id == orderId)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.TicketsEmailedAt, (DateTime?)null), CancellationToken.None);
            throw;
        }
    }
}
