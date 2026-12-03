using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TicketFlow.Application.Abstractions;
using TicketFlow.Application.Common;
using TicketFlow.Application.Tickets;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.Tickets;

/// <summary>Reads the current user's tickets and draws their QR codes.</summary>
public sealed class TicketService : ITicketService
{
    private readonly AppDbContext _db;
    private readonly IQrCodeRenderer _renderer;
    private readonly IQrSigner _signer;
    private readonly IEmailSender _emails;
    private readonly ILogger<TicketService> _logger;

    public TicketService(AppDbContext db, IQrCodeRenderer renderer, IQrSigner signer, IEmailSender emails, ILogger<TicketService> logger)
    {
        _db = db;
        _renderer = renderer;
        _signer = signer;
        _emails = emails;
        _logger = logger;
    }

    public async Task<IReadOnlyList<TicketDto>> ListMineAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        // One SQL query joining tickets + events + ticket_types, straight into DTOs.
        var query =
            from t in _db.Tickets.AsNoTracking()
            where t.UserId == userId
            join e in _db.Events on t.EventId equals e.Id
            join tt in _db.TicketTypes on t.TicketTypeId equals tt.Id
            orderby e.StartsAt, t.IssuedAt
            select new TicketDto(t.Id, t.OrderId, t.EventId, e.Title, e.StartsAt, e.EndsAt,
                e.Venue, e.City, tt.Name, t.Status, t.IssuedAt, t.UsedAt);

        return await query.ToListAsync(cancellationToken);
    }

    public async Task<Result<byte[]>> GetQrPngAsync(Guid userId, Guid ticketId, CancellationToken cancellationToken = default)
    {
        // Filter by owner: someone else's ticket is "not found" (404), never shown.
        var code = await _db.Tickets
            .Where(t => t.Id == ticketId && t.UserId == userId)
            .Select(t => t.Code)
            .SingleOrDefaultAsync(cancellationToken);

        return code is null
            ? Result<byte[]>.Failure(ErrorType.NotFound, "Ticket not found.")
            : Result<byte[]>.Success(_renderer.RenderPng(code));
    }

    // ===================================================================== Transfer

    private const string RecipientNotFound = "We couldn't find a confirmed TicketFlow account with that email.";

    public async Task<Result<TransferResultDto>> TransferAsync(Guid userId, Guid ticketId, TransferTicketRequest request, CancellationToken cancellationToken = default)
    {
        var email = (request.Email ?? string.Empty).Trim();
        if (email.Length is 0 or > 256 || !email.Contains('@'))
        {
            return Result<TransferResultDto>.FieldError("Email", "Enter the email address of the person you're giving the ticket to.");
        }

        // 1. My ticket? (someone else's looks like "not found")
        var ticket = await _db.Tickets.AsNoTracking().SingleOrDefaultAsync(t => t.Id == ticketId && t.UserId == userId, cancellationToken);
        if (ticket is null)
        {
            return Result<TransferResultDto>.Failure(ErrorType.NotFound, "Ticket not found.");
        }

        // 2. Recipient must be a CONFIRMED user. Same generic 404 for "no account" and
        //    "not confirmed", so this endpoint can't be used to discover who has an account.
        var normalized = email.ToUpperInvariant();
        var recipient = await _db.Users.AsNoTracking()
            .Where(u => u.NormalizedEmail == normalized && u.EmailConfirmed)
            .Select(u => new { u.Id, u.Email, u.FullName })
            .SingleOrDefaultAsync(cancellationToken);
        if (recipient is null)
        {
            return Result<TransferResultDto>.Failure(ErrorType.NotFound, RecipientNotFound);
        }
        if (recipient.Id == userId)
        {
            return Result<TransferResultDto>.FieldError("Email", "That's your own account.");
        }

        // 3. Business rules: Valid, transferred fewer than 2 times, event not started.
        var evt = await _db.Events.AsNoTracking().Where(e => e.Id == ticket.EventId).Select(e => new { e.Title, e.StartsAt }).SingleAsync(cancellationToken);
        var now = DateTime.UtcNow;
        if (evt.StartsAt <= now)
        {
            return Result<TransferResultDto>.Failure(ErrorType.Conflict, "The event has already started; tickets can't be transferred any more.");
        }
        var reason = ticket.WhyNotTransferable();
        if (reason is not null)
        {
            return Result<TransferResultDto>.Failure(ErrorType.Conflict, reason);
        }

        // 4. The race-safe part. Two transfers (or a transfer and a gate scan) of the same
        //    ticket at the same moment: the conditional UPDATE "... WHERE Status = 'Valid'"
        //    lets exactly ONE of them change the row; PostgreSQL makes the other wait for
        //    the row lock, then it sees Status = 'Transferred' and updates 0 rows.
        //    The old ticket's change and the new ticket's insert share one transaction.
        var newTicket = ticket.CreateTransferTo(recipient.Id, now, _signer.Sign);
        await using (var transaction = await _db.Database.BeginTransactionAsync(cancellationToken))
        {
            var changed = await _db.Tickets
                .Where(t => t.Id == ticketId && t.UserId == userId && t.Status == TicketStatus.Valid)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TicketStatus.Transferred), cancellationToken);
            if (changed == 0)
            {
                return Result<TransferResultDto>.Failure(ErrorType.Conflict, "This ticket was already transferred or used.");
            }

            _db.Tickets.Add(newTicket);
            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        // 5. Tell both people (after the commit; a failed email doesn't undo the transfer).
        var sender = await _db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new { u.Email, u.FullName }).SingleAsync(cancellationToken);
        var title = WebUtility.HtmlEncode(evt.Title);
        await TrySendAsync(recipient.Email!, $"You received a ticket for {evt.Title}",
            $"<p>Hi {WebUtility.HtmlEncode(recipient.FullName)},</p><p><b>{WebUtility.HtmlEncode(sender.FullName)}</b> sent you a ticket for <b>{title}</b>.</p>" +
            "<p>Open <b>My tickets</b> in TicketFlow LK to see its QR code.</p>", cancellationToken);
        await TrySendAsync(sender.Email!, $"Your ticket for {evt.Title} was transferred",
            $"<p>Hi {WebUtility.HtmlEncode(sender.FullName)},</p><p>Your ticket for <b>{title}</b> now belongs to {WebUtility.HtmlEncode(recipient.Email)}. " +
            "Its old QR code no longer works.</p>", cancellationToken);

        _logger.LogInformation("Ticket {OldTicketId} transferred to user {RecipientId} as {NewTicketId}", ticketId, recipient.Id, newTicket.Id);
        return Result<TransferResultDto>.Success(new TransferResultDto(ticketId, newTicket.Id, recipient.Email!));
    }

    private async Task TrySendAsync(string to, string subject, string html, CancellationToken cancellationToken)
    {
        try
        {
            await _emails.SendAsync(to, subject, html, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not send transfer email");
        }
    }
}