using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TicketFlow.Application.Common;
using TicketFlow.Application.Promotions;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Exceptions;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.Infrastructure.Persistence.Configurations;

namespace TicketFlow.Infrastructure.Promotions;

/// <summary>
/// Create / list / change / delete promo codes for an organizer's OWN events.
/// Another organizer's event looks like "not found" (404), same as the event endpoints.
/// </summary>
public sealed class PromoCodeService : IPromoCodeService
{
    private const string EventNotFound = "Event not found.";
    private const string PromoNotFound = "Promo code not found.";

    private readonly AppDbContext _db;
    private readonly IValidator<PromoCodeRequest> _validator;

    public PromoCodeService(AppDbContext db, IValidator<PromoCodeRequest> validator)
    {
        _db = db;
        _validator = validator;
    }

    public async Task<Result<IReadOnlyList<PromoCodeDto>>> ListAsync(Guid organizerId, Guid eventId, CancellationToken cancellationToken = default)
    {
        if (!await OwnsEventAsync(organizerId, eventId, cancellationToken))
        {
            return Result<IReadOnlyList<PromoCodeDto>>.Failure(ErrorType.NotFound, EventNotFound);
        }

        var codes = await _db.PromoCodes.AsNoTracking()
            .Where(p => p.EventId == eventId)
            .OrderBy(p => p.Code)
            .ToListAsync(cancellationToken);

        return Result<IReadOnlyList<PromoCodeDto>>.Success(codes.Select(p => p.ToDto()).ToList());
    }

    public async Task<Result<PromoCodeDto>> CreateAsync(Guid organizerId, Guid eventId, PromoCodeRequest request, CancellationToken cancellationToken = default)
    {
        var validation = await _validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result<PromoCodeDto>.Invalid(validation);
        }

        if (!await OwnsEventAsync(organizerId, eventId, cancellationToken))
        {
            return Result<PromoCodeDto>.Failure(ErrorType.NotFound, EventNotFound);
        }

        var promo = PromoCode.Create(eventId, request.Code, request.PercentOff, request.AmountOffLkr, request.MaxUses,
            ToUtc(request.ValidFrom), ToUtc(request.ValidTo), request.IsActive, DateTime.UtcNow);
        _db.PromoCodes.Add(promo);

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: PromoCodeConfiguration.CodePerEventIndex
        })
        {
            _db.ChangeTracker.Clear();
            return Result<PromoCodeDto>.Failure(ErrorType.Conflict, $"This event already has the code {promo.Code}.");
        }

        return Result<PromoCodeDto>.Success(promo.ToDto());
    }

    public async Task<Result<PromoCodeDto>> UpdateAsync(Guid organizerId, Guid eventId, Guid promoCodeId, PromoCodeRequest request, CancellationToken cancellationToken = default)
    {
        var validation = await _validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result<PromoCodeDto>.Invalid(validation);
        }

        var promo = await LoadOwnedAsync(organizerId, eventId, promoCodeId, cancellationToken);
        if (promo is null)
        {
            return Result<PromoCodeDto>.Failure(ErrorType.NotFound, PromoNotFound);
        }

        try
        {
            promo.Update(request.PercentOff, request.AmountOffLkr, request.MaxUses, ToUtc(request.ValidFrom), ToUtc(request.ValidTo), request.IsActive);
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (InvalidStateException ex)
        {
            return Result<PromoCodeDto>.Failure(ErrorType.Conflict, ex.Message);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A buyer used the code at this exact moment; the organizer can simply save again.
            return Result<PromoCodeDto>.Failure(ErrorType.Conflict, "The code was used just now. Please reload and save again.");
        }

        return Result<PromoCodeDto>.Success(promo.ToDto());
    }

    public async Task<Result<bool>> DeleteAsync(Guid organizerId, Guid eventId, Guid promoCodeId, CancellationToken cancellationToken = default)
    {
        var promo = await LoadOwnedAsync(organizerId, eventId, promoCodeId, cancellationToken);
        if (promo is null)
        {
            return Result<bool>.Failure(ErrorType.NotFound, PromoNotFound);
        }

        // Orders keep a link to the code they used, so a used code can't disappear.
        if (await _db.Orders.AnyAsync(o => o.PromoCodeId == promo.Id, cancellationToken))
        {
            return Result<bool>.Failure(ErrorType.Conflict, "This code was already used in orders. Switch it off instead of deleting it.");
        }

        _db.PromoCodes.Remove(promo);
        await _db.SaveChangesAsync(cancellationToken);
        return Result<bool>.Success(true);
    }

    private Task<bool> OwnsEventAsync(Guid organizerId, Guid eventId, CancellationToken cancellationToken) =>
        _db.Events.AnyAsync(e => e.Id == eventId && e.OrganizerId == organizerId, cancellationToken);

    private Task<PromoCode?> LoadOwnedAsync(Guid organizerId, Guid eventId, Guid promoCodeId, CancellationToken cancellationToken) =>
        _db.PromoCodes
            .Where(p => p.Id == promoCodeId && p.EventId == eventId)
            .Where(p => _db.Events.Any(e => e.Id == p.EventId && e.OrganizerId == organizerId))
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>JSON dates without "Z" arrive as Unspecified; treat them as UTC (Npgsql requires UTC).</summary>
    private static DateTime? ToUtc(DateTime? value) => value switch
    {
        null => null,
        { Kind: DateTimeKind.Utc } v => v,
        { Kind: DateTimeKind.Local } v => v.ToUniversalTime(),
        var v => DateTime.SpecifyKind(v.Value, DateTimeKind.Utc)
    };
}
