namespace TicketFlow.Domain.Entities;

/// <summary>
/// Links a gate-staff user to an event they may scan tickets for.
/// The pair (EventId, UserId) is the primary key, so the same person
/// can't be assigned to the same event twice.
/// </summary>
public class EventStaff
{
    // For EF Core only.
    private EventStaff()
    {
    }

    public EventStaff(Guid eventId, Guid userId, DateTime assignedAtUtc)
    {
        EventId = eventId;
        UserId = userId;
        AssignedAt = assignedAtUtc;
    }

    public Guid EventId { get; private set; }

    public Guid UserId { get; private set; }

    public DateTime AssignedAt { get; private set; }
}
