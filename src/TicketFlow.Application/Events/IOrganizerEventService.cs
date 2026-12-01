using TicketFlow.Application.Common;

namespace TicketFlow.Application.Events;

/// <summary>
/// Event management for organizers. Every method takes the organizer's user id
/// and only ever touches events that organizer owns; someone else's event is
/// reported as NotFound (so we don't even reveal that it exists).
/// </summary>
public interface IOrganizerEventService
{
    Task<IReadOnlyList<EventSummaryDto>> ListMineAsync(Guid organizerId, CancellationToken cancellationToken = default);

    Task<Result<EventDetailDto>> GetMineAsync(Guid organizerId, Guid eventId, CancellationToken cancellationToken = default);

    Task<Result<EventDetailDto>> CreateAsync(Guid organizerId, CreateEventRequest request, CancellationToken cancellationToken = default);

    Task<Result<EventDetailDto>> UpdateAsync(Guid organizerId, Guid eventId, UpdateEventRequest request, CancellationToken cancellationToken = default);

    Task<Result<EventDetailDto>> PublishAsync(Guid organizerId, Guid eventId, CancellationToken cancellationToken = default);

    Task<Result<EventDetailDto>> CancelAsync(Guid organizerId, Guid eventId, CancellationToken cancellationToken = default);

    Task<Result<TicketTypeDto>> AddTicketTypeAsync(Guid organizerId, Guid eventId, TicketTypeRequest request, CancellationToken cancellationToken = default);

    Task<Result<TicketTypeDto>> UpdateTicketTypeAsync(Guid organizerId, Guid ticketTypeId, TicketTypeRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets or replaces the event's cover image. Checks size (max 2 MB), extension
    /// and the file's real type (magic bytes). The old image file is deleted.
    /// </summary>
    Task<Result<EventDetailDto>> SetImageAsync(Guid organizerId, Guid eventId, Stream content, string fileName, long length, CancellationToken cancellationToken = default);

    Task<Result<EventStaffDto>> AssignStaffAsync(Guid organizerId, Guid eventId, AssignStaffRequest request, CancellationToken cancellationToken = default);
}
