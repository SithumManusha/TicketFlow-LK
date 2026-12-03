using TicketFlow.Domain.Enums;

namespace TicketFlow.Domain.Entities;

/// <summary>
/// One entry ticket for one seat. Created when an order is paid: an order for
/// "3 x General" produces 3 tickets, each with its own QR code.
/// Code is the signed text inside the QR code (see IQrSigner): the gate scanner
/// can check it wasn't forged without trusting the phone that shows it.
/// </summary>
public class Ticket
{
    // For EF Core only.
    private Ticket()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrderId { get; private set; }

    public Guid EventId { get; private set; }

    public Guid TicketTypeId { get; private set; }

    /// <summary>The owner (the buyer).</summary>
    public Guid UserId { get; private set; }

    /// <summary>Signed QR payload, e.g. "TF1.{id}.{signature}". Unique.</summary>
    public string Code { get; private set; } = string.Empty;

    public TicketStatus Status { get; private set; }

    public DateTime IssuedAt { get; private set; }

    /// <summary>When it was scanned at the gate.</summary>
    public DateTime? UsedAt { get; private set; }

    /// <summary>A ticket can change hands at most this many times (stops ticket touting chains).</summary>
    public const int MaxTransfers = 2;

    /// <summary>If this ticket came from a transfer: the ticket it replaced.</summary>
    public Guid? TransferredFromTicketId { get; private set; }

    /// <summary>How many transfers led to this ticket (0 for a ticket bought directly).</summary>
    public int TransferCount { get; private set; }

    /// <summary>
    /// Why this ticket can't be given away right now, or null if it can.
    /// (The service also checks the event hasn't started.)
    /// </summary>
    public string? WhyNotTransferable()
    {
        if (Status != TicketStatus.Valid) return $"This ticket is {Status} and can't be transferred.";
        if (TransferCount >= MaxTransfers) return $"A ticket can be transferred at most {MaxTransfers} times.";
        return null;
    }

    /// <summary>
    /// Creates the NEW ticket for the recipient, with a brand-new id and therefore a
    /// brand-new signed QR code. The caller marks THIS ticket Transferred in the same
    /// transaction, so the old QR code stops working at the gate.
    /// </summary>
    public Ticket CreateTransferTo(Guid newOwnerId, DateTime nowUtc, Func<Guid, string> createCode)
    {
        var reason = WhyNotTransferable();
        if (reason is not null)
        {
            throw new Exceptions.InvalidStateException(reason);
        }

        var copy = Issue(OrderId, EventId, TicketTypeId, newOwnerId, nowUtc, createCode);
        copy.TransferredFromTicketId = Id;
        copy.TransferCount = TransferCount + 1;
        return copy;
    }

    /// <summary>
    /// Scanned at the gate: the ticket can't be used again.
    /// (The database also enforces "one check-in per ticket" with a unique index,
    /// which is what really stops two gates letting the same ticket in at once.)
    /// </summary>
    public void MarkUsed(DateTime nowUtc)
    {
        if (Status != TicketStatus.Valid)
        {
            throw new Exceptions.InvalidStateException($"This ticket is {Status} and can't be used.");
        }

        Status = TicketStatus.Used;
        UsedAt = nowUtc;
    }

    /// <summary>
    /// Offline gates: an offline scan that synced later turned out to be EARLIER than
    /// the scan we already recorded. "First scan wins", so UsedAt moves back to it.
    /// </summary>
    public void MoveUsedAtEarlier(DateTime earlierUtc)
    {
        if (Status != TicketStatus.Used || UsedAt is null || earlierUtc >= UsedAt)
        {
            throw new Exceptions.InvalidStateException("Only a used ticket's scan time can move, and only earlier.");
        }

        UsedAt = earlierUtc;
    }

    /// <summary>
    /// Creates a valid ticket. The code depends on the ticket's own id, so the id is
    /// generated first and then passed to <paramref name="createCode"/> (the QR signer).
    /// </summary>
    public static Ticket Issue(
        Guid orderId, Guid eventId, Guid ticketTypeId, Guid userId, DateTime nowUtc, Func<Guid, string> createCode)
    {
        var ticket = new Ticket
        {
            Id = Guid.NewGuid(),
            OrderId = orderId,
            EventId = eventId,
            TicketTypeId = ticketTypeId,
            UserId = userId,
            Status = TicketStatus.Valid,
            IssuedAt = nowUtc
        };

        ticket.Code = createCode(ticket.Id);
        return ticket;
    }
}
