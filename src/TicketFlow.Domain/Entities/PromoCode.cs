using TicketFlow.Domain.Exceptions;

namespace TicketFlow.Domain.Entities;

/// <summary>
/// A discount code an organizer creates for ONE event, e.g. "EARLYBIRD" = 20% off,
/// or "STUDENT500" = LKR 500 off, optionally limited to N uses and a date window.
///
/// Codes are case-insensitive: we store them in UPPER CASE and compare upper case.
///
/// LIMITED USES AND RACES: UsedCount goes up in the SAME database transaction as the
/// seat hold (BookingService), and this row has an xmin version like ticket_types.
/// If 20 people use a 5-use code at the same moment, only one UPDATE per version
/// wins; the others get a concurrency error, retry with fresh numbers, and once
/// UsedCount reaches MaxUses Redeem() refuses. So exactly 5 orders get the discount.
///
/// A use is given back (ReleaseUse) when the pending order is cancelled or expires,
/// because the discount was never actually paid for.
/// </summary>
public class PromoCode
{
    public const int MaxCodeLength = 30;

    // For EF Core only.
    private PromoCode()
    {
        Code = string.Empty;
    }

    public Guid Id { get; private set; }

    public Guid EventId { get; private set; }

    /// <summary>Always stored in upper case ("earlybird" → "EARLYBIRD").</summary>
    public string Code { get; private set; }

    /// <summary>1–100 percent off. Exactly one of PercentOff / AmountOffLkr is set.</summary>
    public int? PercentOff { get; private set; }

    /// <summary>A fixed amount off the order total, in LKR.</summary>
    public decimal? AmountOffLkr { get; private set; }

    /// <summary>How many orders may use it; null = unlimited.</summary>
    public int? MaxUses { get; private set; }

    /// <summary>Orders currently holding or paid with this code.</summary>
    public int UsedCount { get; private set; }

    /// <summary>Optional window (UTC). Outside it the code doesn't work.</summary>
    public DateTime? ValidFrom { get; private set; }

    public DateTime? ValidTo { get; private set; }

    /// <summary>Organizers can switch a code off without deleting it.</summary>
    public bool IsActive { get; private set; }

    public DateTime CreatedAt { get; private set; }

    /// <summary>PostgreSQL xmin row version (optimistic concurrency, see class comment).</summary>
    public uint Version { get; private set; }

    /// <summary>Upper-cases and trims a code so "  EarlyBird " and "EARLYBIRD" match.</summary>
    public static string Normalize(string code) => (code ?? string.Empty).Trim().ToUpperInvariant();

    public static PromoCode Create(Guid eventId, string code, int? percentOff, decimal? amountOffLkr,
        int? maxUses, DateTime? validFrom, DateTime? validTo, bool isActive, DateTime nowUtc)
    {
        var promo = new PromoCode
        {
            Id = Guid.NewGuid(),
            EventId = eventId,
            Code = Normalize(code),
            CreatedAt = nowUtc
        };

        if (promo.Code.Length is 0 or > MaxCodeLength)
        {
            throw new ArgumentException($"A promo code must be 1 to {MaxCodeLength} characters.", nameof(code));
        }

        promo.Update(percentOff, amountOffLkr, maxUses, validFrom, validTo, isActive);
        return promo;
    }

    /// <summary>Changes the discount and limits (the code text itself never changes).</summary>
    public void Update(int? percentOff, decimal? amountOffLkr, int? maxUses, DateTime? validFrom, DateTime? validTo, bool isActive)
    {
        if (percentOff.HasValue == amountOffLkr.HasValue)
        {
            throw new ArgumentException("Set either a percentage or an amount off, not both.");
        }
        if (percentOff is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(percentOff), "Percent off must be between 1 and 100.");
        }
        if (amountOffLkr is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amountOffLkr), "Amount off must be more than zero.");
        }
        if (maxUses is < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxUses), "Max uses must be at least 1 (leave it empty for unlimited).");
        }
        if (maxUses < UsedCount)
        {
            throw new InvalidStateException($"This code is already used {UsedCount} times; max uses can't be lower.");
        }
        if (validFrom.HasValue && validTo.HasValue && validTo <= validFrom)
        {
            throw new ArgumentException("'Valid to' must be after 'valid from'.");
        }

        PercentOff = percentOff;
        AmountOffLkr = amountOffLkr;
        MaxUses = maxUses;
        ValidFrom = validFrom;
        ValidTo = validTo;
        IsActive = isActive;
    }

    /// <summary>
    /// Why the code can't be used right now, or null if it can. "Used up" is checked
    /// separately in Redeem because it depends on the live counter.
    /// </summary>
    public string? WhyNotUsable(DateTime nowUtc)
    {
        if (!IsActive) return "This promo code is not active.";
        if (ValidFrom.HasValue && nowUtc < ValidFrom) return "This promo code is not valid yet.";
        if (ValidTo.HasValue && nowUtc > ValidTo) return "This promo code has expired.";
        return null;
    }

    public bool IsUsedUp => MaxUses.HasValue && UsedCount >= MaxUses;

    /// <summary>Takes one use. Throws if the code is used up (the caller turns that into 409).</summary>
    public void Redeem()
    {
        if (IsUsedUp)
        {
            throw new InvalidStateException("This promo code has been fully used.");
        }

        UsedCount++;
    }

    /// <summary>Gives a use back (pending order cancelled/expired). Never goes below zero.</summary>
    public void ReleaseUse()
    {
        if (UsedCount > 0)
        {
            UsedCount--;
        }
    }

    /// <summary>
    /// Takes a use back even past MaxUses. Only for a LATE payment on an order that was
    /// already cancelled: the buyer paid the discounted price, so the use must count.
    /// </summary>
    public void ReclaimUseForLatePayment() => UsedCount++;

    /// <summary>
    /// The discount for an order subtotal, rounded to cents and never more than the subtotal.
    /// 15% of LKR 3,333.33 = 499.9995 → 500.00.
    /// </summary>
    public decimal DiscountFor(decimal subtotalLkr)
    {
        var discount = PercentOff.HasValue
            ? Math.Round(subtotalLkr * PercentOff.Value / 100m, 2, MidpointRounding.AwayFromZero)
            : AmountOffLkr!.Value;

        return Math.Min(discount, subtotalLkr);
    }
}
