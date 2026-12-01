namespace TicketFlow.Domain.Enums;

/// <summary>
/// Life cycle of an event. Stored as text in the database.
/// Draft -> Published -> (optionally) Cancelled. Draft can also be cancelled.
/// </summary>
public enum EventStatus
{
    /// <summary>Being prepared by the organizer; not visible to the public.</summary>
    Draft = 0,

    /// <summary>Visible to everyone; tickets can be bought.</summary>
    Published = 1,

    /// <summary>Called off. Can no longer be edited or published.</summary>
    Cancelled = 2
}
