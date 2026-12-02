using TicketFlow.Application.Common;

namespace TicketFlow.Application.CheckIns;

/// <summary>Body of POST /api/checkin: what the gate scanner read, and which event this gate is for.</summary>
public sealed record CheckInRequest(string QrPayload, Guid EventId);

/// <summary>What the scanner should show.</summary>
public enum CheckInResult
{
    /// <summary>Green: let them in. The ticket is now marked used.</summary>
    Valid,

    /// <summary>Amber: this ticket was already scanned (UsedAt says when).</summary>
    AlreadyUsed,

    /// <summary>Red: forged / damaged / unknown / cancelled ticket.</summary>
    Invalid,

    /// <summary>Red: a real ticket, but for a different event.</summary>
    WrongEvent,

    /// <summary>The person scanning isn't allowed to check people in for this event.</summary>
    NotAllowed
}

/// <param name="UsedAt">For AlreadyUsed: when it was first scanned (UTC).</param>
public sealed record CheckInResponse(
    CheckInResult Result, string Message, string? TicketType, string? HolderName, DateTime? UsedAt);

/// <summary>Live numbers for the organizer's dashboard.</summary>
public sealed record CheckInCountDto(Guid EventId, int CheckedIn, int TicketsIssued);

/// <summary>An event the current user may scan tickets for (used by the scanner page).</summary>
public sealed record ScannableEventDto(Guid Id, string Title, DateTime StartsAt, string Venue, string City);

/// <summary>Gate check-in.</summary>
public interface ICheckInService
{
    /// <summary>
    /// Checks a scanned QR code and, if valid, marks the ticket used (exactly once).
    /// <paramref name="isAdmin"/> lets admins scan any event.
    /// </summary>
    Task<CheckInResponse> CheckInAsync(Guid staffUserId, bool isAdmin, CheckInRequest request, CancellationToken cancellationToken = default);

    /// <summary>Check-ins so far for one of the organizer's events (NotFound if not theirs).</summary>
    Task<Result<CheckInCountDto>> GetCountForOrganizerAsync(Guid organizerId, Guid eventId, CancellationToken cancellationToken = default);

    /// <summary>Events this user can scan: assigned as staff, own as organizer, or all (admin). Upcoming / today only.</summary>
    Task<IReadOnlyList<ScannableEventDto>> ListScannableEventsAsync(Guid userId, bool isAdmin, CancellationToken cancellationToken = default);
}
