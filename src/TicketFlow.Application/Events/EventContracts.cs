using TicketFlow.Domain.Enums;

namespace TicketFlow.Application.Events;

// Request and response shapes (DTOs) for event endpoints.
// Times are UTC (send them with a trailing "Z", e.g. "2027-01-15T18:30:00Z").

/// <summary>The fields shared by "create event" and "update event" (lets one validator serve both).</summary>
public interface IEventDetailsRequest
{
    int CategoryId { get; }
    string Title { get; }
    string Description { get; }
    string City { get; }
    string Venue { get; }
    DateTime StartsAt { get; }
    DateTime EndsAt { get; }
}

/// <summary>Body of POST /api/organizer/events. The new event starts as Draft.</summary>
public sealed record CreateEventRequest(
    int CategoryId, string Title, string Description, string City, string Venue,
    DateTime StartsAt, DateTime EndsAt) : IEventDetailsRequest;

/// <summary>Body of PUT /api/organizer/events/{id}.</summary>
public sealed record UpdateEventRequest(
    int CategoryId, string Title, string Description, string City, string Venue,
    DateTime StartsAt, DateTime EndsAt) : IEventDetailsRequest;

/// <summary>Body of POST .../ticket-types and PUT /api/organizer/ticket-types/{id}.</summary>
public sealed record TicketTypeRequest(string Name, decimal PriceLkr, int Capacity);

/// <summary>Body of POST /api/organizer/events/{id}/staff.</summary>
public sealed record AssignStaffRequest(string Email);

/// <summary>One ticket type, including how many seats are left.</summary>
public sealed record TicketTypeDto(
    Guid Id, string Name, decimal PriceLkr, int Capacity, int Sold, int Held, int Available);

/// <summary>Short version of an event for lists.</summary>
/// <param name="MinPriceLkr">Cheapest ticket price, or null if there are no ticket types yet.</param>
/// <param name="SeatsLeft">Available seats across all ticket types.</param>
/// <param name="Capacity">Total seats across all ticket types.</param>
public sealed record EventSummaryDto(
    Guid Id, string Title, string City, string Venue, DateTime StartsAt, DateTime EndsAt,
    EventStatus Status, int CategoryId, string CategoryName, string? ImageUrl,
    decimal? MinPriceLkr, int SeatsLeft, int Capacity);

/// <summary>Full event, including its ticket types.</summary>
public sealed record EventDetailDto(
    Guid Id, Guid OrganizerId, int CategoryId, string CategoryName, string Title, string Description,
    string City, string Venue, DateTime StartsAt, DateTime EndsAt, string? ImageUrl, EventStatus Status,
    DateTime CreatedAt, DateTime UpdatedAt, IReadOnlyList<TicketTypeDto> TicketTypes);

/// <summary>Returned after assigning gate staff.</summary>
public sealed record EventStaffDto(Guid EventId, Guid UserId, string Email, bool RoleGranted, bool AlreadyAssigned);
