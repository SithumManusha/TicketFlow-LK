using TicketFlow.Application.Common;
using TicketFlow.Domain.Enums;

namespace TicketFlow.Application.Organizers;

/// <summary>
/// Organizer application workflow: a user applies, an admin approves or rejects.
/// Implemented in Infrastructure because it needs the database and Identity roles.
/// </summary>
public interface IOrganizerService
{
    /// <summary>Creates a Pending application for the user. Conflict if they already applied.</summary>
    Task<Result<OrganizerRequestDto>> ApplyAsync(Guid userId, ApplyOrganizerRequest request, CancellationToken cancellationToken = default);

    /// <summary>Lists applications, optionally only those with the given status (newest first).</summary>
    Task<IReadOnlyList<OrganizerRequestDto>> ListAsync(OrganizerStatus? status, CancellationToken cancellationToken = default);

    /// <summary>Approves a Pending application, gives the Organizer role and emails the user.</summary>
    Task<Result<OrganizerRequestDto>> ApproveAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Rejects a Pending application with a reason and emails the user.</summary>
    Task<Result<OrganizerRequestDto>> RejectAsync(Guid userId, RejectOrganizerRequest request, CancellationToken cancellationToken = default);
}
