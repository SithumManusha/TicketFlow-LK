using TicketFlow.Domain.Enums;
using TicketFlow.Domain.Exceptions;

namespace TicketFlow.Domain.Entities;

/// <summary>
/// An event (concert, match, workshop...) created by an organizer.
/// This is an "aggregate root": ticket types are changed only through the
/// Event's methods, so all rules (e.g. unique ticket names, no edits after
/// cancelling) are checked in one place. Breaking a rule throws
/// InvalidStateException, which the API returns as HTTP 409.
/// </summary>
public class Event
{
    // The real list. Outside code only sees a read-only view (TicketTypes).
    private readonly List<TicketType> _ticketTypes = new();

    // For EF Core only.
    private Event()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>The organizer (user id) who owns this event.</summary>
    public Guid OrganizerId { get; private set; }

    public int CategoryId { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string Description { get; private set; } = string.Empty;

    public string City { get; private set; } = string.Empty;

    public string Venue { get; private set; } = string.Empty;

    /// <summary>Start time in UTC.</summary>
    public DateTime StartsAt { get; private set; }

    /// <summary>End time in UTC.</summary>
    public DateTime EndsAt { get; private set; }

    /// <summary>Relative URL of the cover image, e.g. /uploads/events/abc.png.</summary>
    public string? ImageUrl { get; private set; }

    public EventStatus Status { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public IReadOnlyCollection<TicketType> TicketTypes => _ticketTypes.AsReadOnly();

    /// <summary>Creates a new event in Draft status.</summary>
    public static Event Create(
        Guid organizerId, int categoryId, string title, string description,
        string city, string venue, DateTime startsAt, DateTime endsAt, DateTime nowUtc)
    {
        var evt = new Event
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizerId,
            Status = EventStatus.Draft,
            CreatedAt = nowUtc
        };

        evt.ApplyDetails(categoryId, title, description, city, venue, startsAt, endsAt, nowUtc);
        return evt;
    }

    /// <summary>Edit the main details. Not allowed once the event is cancelled.</summary>
    public void UpdateDetails(
        int categoryId, string title, string description,
        string city, string venue, DateTime startsAt, DateTime endsAt, DateTime nowUtc)
    {
        EnsureNotCancelled();
        ApplyDetails(categoryId, title, description, city, venue, startsAt, endsAt, nowUtc);
    }

    /// <summary>
    /// Make the event public. Rules: must be a Draft, must have at least one
    /// ticket type, and must start in the future.
    /// </summary>
    public void Publish(DateTime nowUtc)
    {
        if (Status != EventStatus.Draft)
        {
            throw new InvalidStateException($"Only Draft events can be published (this one is {Status}).");
        }

        if (_ticketTypes.Count == 0)
        {
            throw new InvalidStateException("Add at least one ticket type before publishing.");
        }

        if (StartsAt <= nowUtc)
        {
            throw new InvalidStateException("Events that have already started cannot be published.");
        }

        Status = EventStatus.Published;
        UpdatedAt = nowUtc;
    }

    /// <summary>Call the event off. (Refunding tickets already sold is not automated yet.)</summary>
    public void Cancel(DateTime nowUtc)
    {
        EnsureNotCancelled();
        Status = EventStatus.Cancelled;
        UpdatedAt = nowUtc;
    }

    /// <summary>Add a ticket type. Names must be unique within the event (case-insensitive).</summary>
    public TicketType AddTicketType(string name, decimal priceLkr, int capacity, DateTime nowUtc)
    {
        EnsureNotCancelled();
        EnsureUniqueTicketName(name, exceptId: null);

        var ticketType = new TicketType(Id, name, priceLkr, capacity);
        _ticketTypes.Add(ticketType);
        UpdatedAt = nowUtc;
        return ticketType;
    }

    /// <summary>Edit one of this event's ticket types, keeping names unique.</summary>
    public TicketType UpdateTicketType(Guid ticketTypeId, string name, decimal priceLkr, int capacity, DateTime nowUtc)
    {
        EnsureNotCancelled();

        var ticketType = _ticketTypes.SingleOrDefault(t => t.Id == ticketTypeId)
            ?? throw new InvalidOperationException("Ticket type does not belong to this event.");

        EnsureUniqueTicketName(name, exceptId: ticketTypeId);
        ticketType.UpdateDetails(name, priceLkr, capacity);
        UpdatedAt = nowUtc;
        return ticketType;
    }

    /// <summary>Set (or replace) the cover image URL.</summary>
    public void SetImage(string imageUrl, DateTime nowUtc)
    {
        EnsureNotCancelled();
        ImageUrl = imageUrl;
        UpdatedAt = nowUtc;
    }

    // ------------------------------------------------------------- helpers

    private void ApplyDetails(
        int categoryId, string title, string description,
        string city, string venue, DateTime startsAt, DateTime endsAt, DateTime nowUtc)
    {
        var start = ToUtc(startsAt);
        var end = ToUtc(endsAt);
        if (end <= start)
        {
            throw new ArgumentException("The event must end after it starts.", nameof(endsAt));
        }

        CategoryId = categoryId;
        Title = title.Trim();
        Description = description.Trim();
        City = city.Trim();
        Venue = venue.Trim();
        StartsAt = start;
        EndsAt = end;
        UpdatedAt = nowUtc;
    }

    private void EnsureNotCancelled()
    {
        if (Status == EventStatus.Cancelled)
        {
            throw new InvalidStateException("This event is cancelled and can no longer be changed.");
        }
    }

    private void EnsureUniqueTicketName(string name, Guid? exceptId)
    {
        var exists = _ticketTypes.Any(t =>
            t.Id != exceptId && string.Equals(t.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

        if (exists)
        {
            throw new InvalidStateException($"A ticket type named '{name.Trim()}' already exists for this event.");
        }
    }

    /// <summary>
    /// PostgreSQL "timestamp with time zone" columns require UTC values.
    /// Times sent without a zone are treated as UTC; others are converted.
    /// </summary>
    private static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        _ => value.ToUniversalTime()
    };
}
