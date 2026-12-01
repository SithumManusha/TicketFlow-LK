using TicketFlow.Domain.Enums;
using TicketFlow.Domain.Exceptions;

namespace TicketFlow.Domain.Entities;

/// <summary>
/// A user's application to become an event organizer.
/// The business rules live here ("rich domain model"): only a Pending
/// application can be approved or rejected. Setters are private so nobody
/// can change the status without going through these rules.
/// </summary>
public class OrganizerProfile
{
    // Parameterless constructor for EF Core only (it uses it when loading rows).
    private OrganizerProfile()
    {
    }

    /// <summary>Creates a new application in the Pending state.</summary>
    public OrganizerProfile(Guid userId, string orgName, string phone, DateTime createdAtUtc)
    {
        UserId = userId;
        OrgName = orgName;
        Phone = phone;
        Status = OrganizerStatus.Pending;
        CreatedAt = createdAtUtc;
    }

    /// <summary>Primary key AND link to the user (one application per user).</summary>
    public Guid UserId { get; private set; }

    /// <summary>Name of the organization (club, company, society...).</summary>
    public string OrgName { get; private set; } = string.Empty;

    /// <summary>Contact phone number.</summary>
    public string Phone { get; private set; } = string.Empty;

    public OrganizerStatus Status { get; private set; }

    /// <summary>When the user applied (UTC).</summary>
    public DateTime CreatedAt { get; private set; }

    /// <summary>When an admin approved or rejected it (UTC); null while Pending.</summary>
    public DateTime? ReviewedAt { get; private set; }

    /// <summary>Why it was rejected; null unless Rejected.</summary>
    public string? RejectionReason { get; private set; }

    /// <summary>Accept the application. Only allowed while Pending.</summary>
    public void Approve(DateTime nowUtc)
    {
        EnsurePending();
        Status = OrganizerStatus.Approved;
        ReviewedAt = nowUtc;
        RejectionReason = null;
    }

    /// <summary>Decline the application with a reason. Only allowed while Pending.</summary>
    public void Reject(string reason, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("A rejection reason is required.", nameof(reason));
        }

        EnsurePending();
        Status = OrganizerStatus.Rejected;
        ReviewedAt = nowUtc;
        RejectionReason = reason.Trim();
    }

    private void EnsurePending()
    {
        if (Status != OrganizerStatus.Pending)
        {
            throw new InvalidStateException($"This organizer request is already {Status}.");
        }
    }
}
