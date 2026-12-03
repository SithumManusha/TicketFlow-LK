namespace TicketFlow.Domain.Enums;

/// <summary>State of one issued ticket (one ticket = one seat = one QR code).</summary>
public enum TicketStatus
{
    /// <summary>Can be scanned at the gate.</summary>
    Valid = 0,

    /// <summary>Already scanned at the gate (see CheckInService).</summary>
    Used = 1,

    /// <summary>No longer valid (e.g. event cancelled and refunded).</summary>
    Cancelled = 2,

    /// <summary>Given to someone else: this QR code is dead, the new owner has a new ticket.</summary>
    Transferred = 3
}
