using FluentValidation;
using TicketFlow.Application.Common;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;

namespace TicketFlow.Application.Waitlist;

/// <summary>Body of POST /api/events/{eventId}/waitlist: which sold-out ticket type and how many.</summary>
public sealed record JoinWaitlistRequest(Guid TicketTypeId, int Quantity);

/// <summary>
/// One of my waitlist entries. Position is my place in the queue (1 = next),
/// only while Waiting. While Offered, OfferOrderId + OfferExpiresAt say what to pay and by when.
/// </summary>
public sealed record WaitlistEntryDto(
    Guid Id,
    Guid EventId,
    string EventTitle,
    DateTime EventStartsAt,
    Guid TicketTypeId,
    string TicketTypeName,
    int Quantity,
    WaitlistStatus Status,
    int? Position,
    DateTime CreatedAt,
    Guid? OfferOrderId,
    DateTime? OfferExpiresAt);

public interface IWaitlistService
{
    /// <summary>Join the queue. Only allowed while fewer seats are free than requested.</summary>
    Task<Result<WaitlistEntryDto>> JoinAsync(Guid userId, Guid eventId, JoinWaitlistRequest request, CancellationToken cancellationToken = default);

    /// <summary>My entries, newest first, with my position for Waiting ones.</summary>
    Task<IReadOnlyList<WaitlistEntryDto>> ListMineAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Leave the queue (a Waiting entry only; an offer is declined by cancelling its order).</summary>
    Task<Result<bool>> LeaveAsync(Guid userId, Guid entryId, CancellationToken cancellationToken = default);
}

public sealed class JoinWaitlistRequestValidator : AbstractValidator<JoinWaitlistRequest>
{
    public JoinWaitlistRequestValidator()
    {
        RuleFor(r => r.TicketTypeId).NotEmpty();
        RuleFor(r => r.Quantity).InclusiveBetween(1, WaitlistEntry.MaxQuantity)
            .WithMessage($"You can wait for 1 to {WaitlistEntry.MaxQuantity} tickets.");
    }
}
