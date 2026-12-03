namespace TicketFlow.Domain.Enums;

/// <summary>Where one person is in the waitlist for a sold-out ticket type.</summary>
public enum WaitlistStatus
{
    /// <summary>In the queue, waiting for seats to free up.</summary>
    Waiting = 0,

    /// <summary>Seats were held for them (a Pending order) and they have a short time to pay.</summary>
    Offered = 1,

    /// <summary>They paid for the offered order. Done.</summary>
    Accepted = 2,

    /// <summary>The offer ran out unpaid; the seats went to the next person.</summary>
    Expired = 3,

    /// <summary>They left the queue (or cancelled the offered order, or the event ended).</summary>
    Cancelled = 4
}
