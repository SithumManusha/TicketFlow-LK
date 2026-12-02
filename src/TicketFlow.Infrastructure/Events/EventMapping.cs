using TicketFlow.Application.Events;
using TicketFlow.Domain.Entities;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.Events;

/// <summary>
/// Converts Event entities into DTOs. Shared by the organizer and public event services.
/// </summary>
internal static class EventMapping
{
    /// <summary>
    /// Turns an event query into summary DTOs INSIDE the database query (projection):
    /// EF translates this to one SQL statement that joins categories and calculates
    /// the cheapest price and remaining seats, without loading whole entities.
    /// Apply Where/OrderBy/Skip/Take BEFORE calling this.
    /// </summary>
    public static IQueryable<EventSummaryDto> ProjectToSummary(this IQueryable<Event> events, AppDbContext db) =>
        events.Join(db.Categories, e => e.CategoryId, c => c.Id, (e, c) => new EventSummaryDto(
            e.Id, e.Title, e.City, e.Venue, e.StartsAt, e.EndsAt, e.Status, e.CategoryId, c.Name, e.ImageUrl,
            e.TicketTypes.Min(t => (decimal?)t.PriceLkr),
            e.TicketTypes.Sum(t => t.Capacity - t.Sold - t.Held),
            e.TicketTypes.Sum(t => t.Capacity))); // total seats, so the UI can say "almost sold out"

    /// <summary>Builds the full DTO from an event loaded with its ticket types.</summary>
    public static EventDetailDto ToDetailDto(this Event e, string categoryName) =>
        new(e.Id, e.OrganizerId, e.CategoryId, categoryName, e.Title, e.Description, e.City, e.Venue,
            e.StartsAt, e.EndsAt, e.ImageUrl, e.Status, e.CreatedAt, e.UpdatedAt,
            e.TicketTypes.OrderBy(t => t.PriceLkr).Select(ToDto).ToList());

    public static TicketTypeDto ToDto(this TicketType t) =>
        new(t.Id, t.Name, t.PriceLkr, t.Capacity, t.Sold, t.Held, t.Available);
}
