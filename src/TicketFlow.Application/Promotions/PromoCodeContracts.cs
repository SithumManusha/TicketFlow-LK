using FluentValidation;
using TicketFlow.Application.Common;
using TicketFlow.Domain.Entities;

namespace TicketFlow.Application.Promotions;

/// <summary>
/// Body of POST/PUT /api/organizer/events/{eventId}/promo-codes.
/// Set EITHER PercentOff (1–100) OR AmountOffLkr. Code is ignored on update
/// (a code's text never changes, because buyers may already have it).
/// </summary>
public sealed record PromoCodeRequest(
    string Code, int? PercentOff, decimal? AmountOffLkr, int? MaxUses,
    DateTime? ValidFrom, DateTime? ValidTo, bool IsActive = true);

public sealed record PromoCodeDto(
    Guid Id, Guid EventId, string Code, int? PercentOff, decimal? AmountOffLkr, int? MaxUses, int UsedCount,
    DateTime? ValidFrom, DateTime? ValidTo, bool IsActive, DateTime CreatedAt);

/// <summary>Organizer management of promo codes. Only the event's own organizer gets in (others: 404).</summary>
public interface IPromoCodeService
{
    Task<Result<IReadOnlyList<PromoCodeDto>>> ListAsync(Guid organizerId, Guid eventId, CancellationToken cancellationToken = default);

    /// <summary>Conflict (409) if the event already has this code (case-insensitive).</summary>
    Task<Result<PromoCodeDto>> CreateAsync(Guid organizerId, Guid eventId, PromoCodeRequest request, CancellationToken cancellationToken = default);

    Task<Result<PromoCodeDto>> UpdateAsync(Guid organizerId, Guid eventId, Guid promoCodeId, PromoCodeRequest request, CancellationToken cancellationToken = default);

    /// <summary>Only never-used codes can be deleted (409 otherwise: switch it off instead).</summary>
    Task<Result<bool>> DeleteAsync(Guid organizerId, Guid eventId, Guid promoCodeId, CancellationToken cancellationToken = default);
}

public static class PromoCodeMapping
{
    public static PromoCodeDto ToDto(this PromoCode p) =>
        new(p.Id, p.EventId, p.Code, p.PercentOff, p.AmountOffLkr, p.MaxUses, p.UsedCount, p.ValidFrom, p.ValidTo, p.IsActive, p.CreatedAt);
}

/// <summary>Validates promo code requests before the domain sees them (nice 400 field errors).</summary>
public sealed class PromoCodeRequestValidator : AbstractValidator<PromoCodeRequest>
{
    public PromoCodeRequestValidator()
    {
        RuleFor(x => x.Code)
            .NotEmpty().WithMessage("Code is required.")
            .MaximumLength(PromoCode.MaxCodeLength)
            .Matches("^[A-Za-z0-9_-]+$").WithMessage("Use only letters, numbers, '-' and '_' (no spaces).");

        RuleFor(x => x)
            .Must(x => x.PercentOff.HasValue != x.AmountOffLkr.HasValue)
            .WithName("PercentOff")
            .WithMessage("Set either a percentage or an amount off, not both.");

        RuleFor(x => x.PercentOff).InclusiveBetween(1, 100).When(x => x.PercentOff.HasValue)
            .WithMessage("Percent off must be between 1 and 100.");
        RuleFor(x => x.AmountOffLkr).GreaterThan(0).LessThanOrEqualTo(1_000_000).When(x => x.AmountOffLkr.HasValue)
            .WithMessage("Amount off must be more than 0 and at most LKR 1,000,000.");
        RuleFor(x => x.MaxUses).GreaterThanOrEqualTo(1).When(x => x.MaxUses.HasValue)
            .WithMessage("Max uses must be at least 1 (leave it empty for unlimited).");
        RuleFor(x => x.ValidTo).GreaterThan(x => x.ValidFrom).When(x => x.ValidFrom.HasValue && x.ValidTo.HasValue)
            .WithMessage("'Valid to' must be after 'valid from'.");
    }
}
