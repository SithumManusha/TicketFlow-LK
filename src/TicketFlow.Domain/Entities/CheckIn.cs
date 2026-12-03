namespace TicketFlow.Domain.Entities;

/// <summary>
/// A record that a ticket was scanned and let in at the gate.
/// TicketId is UNIQUE in the database: a ticket can be checked in only once,
/// even if two gates scan the same QR code at the same moment.
///
/// Offline gates (see docs/offline-scanner.md) scan without a connection and upload
/// their scans later. DeviceId says which scanner made the scan; ScannedAt is the
/// time ON THAT DEVICE, not the upload time.
/// </summary>
public class CheckIn
{
    /// <summary>Longest scanner device id we store.</summary>
    public const int MaxDeviceIdLength = 64;

    // For EF Core only.
    private CheckIn()
    {
    }

    public CheckIn(Guid ticketId, Guid eventId, Guid staffUserId, DateTime scannedAtUtc, string? deviceId = null)
    {
        Id = Guid.NewGuid();
        TicketId = ticketId;
        EventId = eventId;
        StaffUserId = staffUserId;
        ScannedAt = scannedAtUtc;
        DeviceId = deviceId;
    }

    public Guid Id { get; private set; }

    public Guid TicketId { get; private set; }

    public Guid EventId { get; private set; }

    /// <summary>Who scanned it (gate staff, organizer or admin).</summary>
    public Guid StaffUserId { get; private set; }

    public DateTime ScannedAt { get; private set; }

    /// <summary>The scanner device (a random id it made up for itself). Null for online scans.</summary>
    public string? DeviceId { get; private set; }

    /// <summary>
    /// "First scan wins": an offline scan uploaded later happened BEFORE this one,
    /// so it becomes the official check-in (the later one is reported as a conflict).
    /// </summary>
    public void ReplaceWithEarlierScan(Guid staffUserId, DateTime scannedAtUtc, string? deviceId)
    {
        if (scannedAtUtc >= ScannedAt)
        {
            throw new Exceptions.InvalidStateException("Only an earlier scan can replace the recorded one.");
        }

        StaffUserId = staffUserId;
        ScannedAt = scannedAtUtc;
        DeviceId = deviceId;
    }
}
