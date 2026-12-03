using TicketFlow.Application.Common;
using TicketFlow.Domain.Enums;

namespace TicketFlow.Application.Tickets;

/// <summary>One of my tickets, with the event details needed to show it in a list.</summary>
public sealed record TicketDto(
    Guid Id, Guid OrderId, Guid EventId, string EventTitle, DateTime StartsAt, DateTime EndsAt,
    string Venue, string City, string TicketTypeName, TicketStatus Status, DateTime IssuedAt, DateTime? UsedAt);

/// <summary>The buyer's own tickets. A user can never see someone else's ticket (404).</summary>
public interface ITicketService
{
    /// <summary>All my tickets, soonest event first.</summary>
    Task<IReadOnlyList<TicketDto>> ListMineAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>The QR code image (PNG) of one of my tickets.</summary>
    Task<Result<byte[]>> GetQrPngAsync(Guid userId, Guid ticketId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gives one of my Valid tickets to another CONFIRMED user (by email). The old QR
    /// stops working and the recipient gets a new ticket with a new QR. Unknown or
    /// unconfirmed recipient -> generic 404 (we don't reveal who has an account).
    /// </summary>
    Task<Result<TransferResultDto>> TransferAsync(Guid userId, Guid ticketId, TransferTicketRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Body of POST /api/me/tickets/{id}/transfer.</summary>
public sealed record TransferTicketRequest(string Email);

/// <summary>The recipient's new ticket id (the old one is now Transferred).</summary>
public sealed record TransferResultDto(Guid OldTicketId, Guid NewTicketId, string RecipientEmail);
