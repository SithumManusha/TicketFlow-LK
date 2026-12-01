namespace TicketFlow.Domain.Enums;

/// <summary>State of one issued ticket (one ticket = one seat = one QR code).</summary>
public enum TicketStatus
{
    /// <summary>Can be scanned at the gate.</summary>
    Valid = 0,

    /// <summary>Already scanned at the gate (gate scanning comes in a later day).</summary>
    Used = 1,

    /// <summary>No longer valid (e.g. event cancelled and refunded).</summary>
    Cancelled = 2
}
