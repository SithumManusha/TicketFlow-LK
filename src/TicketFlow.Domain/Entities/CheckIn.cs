namespace TicketFlow.Domain.Entities;

/// <summary>
/// A record that a ticket was scanned and let in at the gate.
/// TicketId is UNIQUE in the database: a ticket can be checked in only once,
/// even if two gates scan the same QR code at the same moment.
/// </summary>
public class CheckIn
{
    // For EF Core only.
    private CheckIn()
    {
    }

    public CheckIn(Guid ticketId, Guid eventId, Guid staffUserId, DateTime scannedAtUtc)
    {
        Id = Guid.NewGuid();
        TicketId = ticketId;
        EventId = eventId;
        StaffUserId = staffUserId;
        ScannedAt = scannedAtUtc;
    }

    public Guid Id { get; private set; }

    public Guid TicketId { get; private set; }

    public Guid EventId { get; private set; }

    /// <summary>Who scanned it (gate staff, organizer or admin).</summary>
    public Guid StaffUserId { get; private set; }

    public DateTime ScannedAt { get; private set; }
}
