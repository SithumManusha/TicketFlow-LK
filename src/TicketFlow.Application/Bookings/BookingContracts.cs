using FluentValidation;
using TicketFlow.Application.Common;
using TicketFlow.Domain.Enums;

namespace TicketFlow.Application.Bookings;

// ---------------------------------------------------------------- requests

/// <summary>One line of a reservation: which ticket type and how many.</summary>
public sealed record ReserveItem(Guid TicketTypeId, int Quantity);

/// <summary>
/// Body of POST /api/orders. Note there is NO price here: prices always come
/// from the database, so a client can't decide what it pays.
/// </summary>
/// <param name="PromoCode">Optional discount code (case-insensitive). Invalid/expired/inactive → 400; used up → 409.</param>
public sealed record ReserveRequest(IReadOnlyList<ReserveItem> Items, string? PromoCode = null);

// ---------------------------------------------------------------- responses

public sealed record OrderItemDto(
    Guid TicketTypeId, string TicketTypeName, int Quantity, decimal UnitPriceLkr, decimal LineTotalLkr);

/// <summary>An order as returned by the API.</summary>
/// <param name="ExpiresAt">Seats are held until this time (UTC) unless the order is paid.</param>
/// <param name="TotalLkr">What the buyer pays (SubtotalLkr - DiscountLkr).</param>
public sealed record OrderDto(
    Guid Id, Guid EventId, string EventTitle, OrderStatus Status, decimal TotalLkr,
    DateTime CreatedAt, DateTime ExpiresAt, IReadOnlyList<OrderItemDto> Items,
    decimal SubtotalLkr = 0, decimal DiscountLkr = 0, string? PromoCode = null);

/// <summary>Response of POST /api/orders/{id}/checkout: send the buyer's browser to CheckoutUrl.</summary>
/// <param name="ExpiresAt">The payment page (and the seat hold) end at this time (UTC).</param>
public sealed record CheckoutDto(string CheckoutUrl, string SessionId, DateTime ExpiresAt);

// ---------------------------------------------------------------- service

/// <summary>Reserving, viewing and cancelling orders. Users only ever see their own orders.</summary>
public interface IBookingService
{
    /// <summary>
    /// Holds seats for 10 minutes and creates a Pending order.
    /// Conflict when sold out, when the user already has a pending order for the
    /// event, or when there's too much contention after several retries.
    /// </summary>
    Task<Result<OrderDto>> ReserveAsync(Guid userId, ReserveRequest request, CancellationToken cancellationToken = default);

    Task<Result<OrderDto>> GetAsync(Guid userId, Guid orderId, CancellationToken cancellationToken = default);

    /// <summary>Cancels a Pending order, releases its seats and closes its payment page.</summary>
    Task<Result<bool>> CancelAsync(Guid userId, Guid orderId, CancellationToken cancellationToken = default);

    /// <summary>All my orders, newest first.</summary>
    Task<IReadOnlyList<OrderDto>> ListMineAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates (or re-uses) a Stripe payment page for a Pending order and extends the
    /// seat hold to the page's expiry. Unavailable (503) when payments aren't configured.
    /// </summary>
    Task<Result<CheckoutDto>> StartCheckoutAsync(Guid userId, Guid orderId, CancellationToken cancellationToken = default);
}

// ---------------------------------------------------------------- validation

/// <summary>Validates POST /api/orders.</summary>
public sealed class ReserveRequestValidator : AbstractValidator<ReserveRequest>
{
    public const int MaxTicketsPerOrder = 10;

    public ReserveRequestValidator()
    {
        RuleFor(x => x.Items)
            .NotEmpty().WithMessage("Choose at least one ticket.");

        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.TicketTypeId).NotEmpty().WithMessage("Ticket type is required.");
            item.RuleFor(i => i.Quantity)
                .InclusiveBetween(1, MaxTicketsPerOrder)
                .WithMessage($"Quantity must be between 1 and {MaxTicketsPerOrder}.");
        });

        RuleFor(x => x.PromoCode).MaximumLength(TicketFlow.Domain.Entities.PromoCode.MaxCodeLength)
            .WithMessage("That promo code is not valid.");

        // "When(...)" so these don't run (and crash) if Items is null.
        When(x => x.Items is { Count: > 0 }, () =>
        {
            RuleFor(x => x.Items)
                .Must(items => items.Sum(i => i.Quantity) <= MaxTicketsPerOrder)
                .WithMessage($"You can buy at most {MaxTicketsPerOrder} tickets per order.");

            RuleFor(x => x.Items)
                .Must(items => items.Select(i => i.TicketTypeId).Distinct().Count() == items.Count)
                .WithMessage("Each ticket type can appear only once; change its quantity instead.");
        });
    }
}
