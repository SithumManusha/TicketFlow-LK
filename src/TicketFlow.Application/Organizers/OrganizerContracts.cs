using TicketFlow.Domain.Enums;

namespace TicketFlow.Application.Organizers;

// Request/response shapes for the organizer application endpoints.

/// <summary>Body of POST /api/organizers/apply.</summary>
public sealed record ApplyOrganizerRequest(string OrgName, string Phone);

/// <summary>Body of POST /api/admin/organizer-requests/{userId}/reject.</summary>
public sealed record RejectOrganizerRequest(string Reason);

/// <summary>One organizer application as shown to admins (and returned after applying).</summary>
public sealed record OrganizerRequestDto(
    Guid UserId,
    string Email,
    string FullName,
    string OrgName,
    string Phone,
    OrganizerStatus Status,
    DateTime CreatedAt,
    DateTime? ReviewedAt,
    string? RejectionReason);
