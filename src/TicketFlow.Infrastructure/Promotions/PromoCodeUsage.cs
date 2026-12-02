using Microsoft.EntityFrameworkCore;
using TicketFlow.Domain.Entities;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.Promotions;

/// <summary>
/// One place for "this pending order no longer needs its promo code use".
/// Called from every path that releases a pending order's seats (cancel, expiry job,
/// a buyer's own stale hold, Stripe's checkout.session.expired), INSIDE that path's
/// transaction and retry loop. The promo row is loaded TRACKED so its xmin version
/// protects the counter exactly like ticket_types.
/// </summary>
public static class PromoCodeUsage
{
    public static async Task ReleaseAsync(AppDbContext db, Order order, CancellationToken cancellationToken)
    {
        if (order.PromoCodeId is not { } promoId)
        {
            return;
        }

        var promo = await db.PromoCodes.SingleOrDefaultAsync(p => p.Id == promoId, cancellationToken);
        promo?.ReleaseUse();
    }

    /// <summary>A late payment on an already-released order: the use counts again.</summary>
    public static async Task ReclaimAsync(AppDbContext db, Order order, CancellationToken cancellationToken)
    {
        if (order.PromoCodeId is not { } promoId)
        {
            return;
        }

        var promo = await db.PromoCodes.SingleOrDefaultAsync(p => p.Id == promoId, cancellationToken);
        promo?.ReclaimUseForLatePayment();
    }
}
