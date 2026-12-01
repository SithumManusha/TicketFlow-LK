namespace TicketFlow.Domain.Enums;

/// <summary>
/// Where an organizer application is in the review process.
/// Stored as text ("Pending", "Approved", "Rejected") in the database.
/// </summary>
public enum OrganizerStatus
{
    /// <summary>Waiting for an admin to review it.</summary>
    Pending = 0,

    /// <summary>An admin accepted it; the user now has the Organizer role.</summary>
    Approved = 1,

    /// <summary>An admin declined it (see RejectionReason).</summary>
    Rejected = 2
}
