using TicketFlow.Domain.Enums;
using TicketFlow.Domain.Exceptions;

namespace TicketFlow.Domain.Entities;

/// <summary>
/// One person waiting for seats of a SOLD-OUT ticket type.
///
/// Life of an entry:
///   Waiting  --(seats free up, they are first in line)--> Offered
///   Offered  --(they pay the held order)-----------------> Accepted
///   Offered  --(15 minutes pass unpaid)-------------------> Expired  (next person gets the seats)
///   Waiting/Offered --(they leave / cancel the order)----> Cancelled
///
/// "First come, first served": the queue order is CreatedAt (then Id as a tie-break).
/// ProcessWaitlistJob makes the offers; this class only guards the state changes.
/// </summary>
public class WaitlistEntry
{
    /// <summary>How long an offer holds the seats before passing to the next person.</summary>
    public const int OfferMinutes = 15;

    /// <summary>Most tickets one person can wait for (same limit as one order line).</summary>
    public const int MaxQuantity = 4;

    // For EF Core only.
    private WaitlistEntry()
    {
    }

    public Guid Id { get; private set; }

    public Guid EventId { get; private set; }

    public Guid TicketTypeId { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>How many tickets they want (1-4). They are offered all of them or none.</summary>
    public int Quantity { get; private set; }

    public WaitlistStatus Status { get; private set; }

    /// <summary>When they joined: their place in the queue.</summary>
    public DateTime CreatedAt { get; private set; }

    public DateTime? OfferedAt { get; private set; }

    /// <summary>The offer's deadline (the held order's ExpiresAt at the time of the offer).</summary>
    public DateTime? OfferExpiresAt { get; private set; }

    /// <summary>The Pending order that holds the offered seats.</summary>
    public Guid? OfferOrderId { get; private set; }

    /// <summary>
    /// Row version (PostgreSQL xmin). If two job runs try to offer the SAME entry at
    /// the same time, only one save wins; the other retries and sees it is already Offered.
    /// </summary>
    public uint Version { get; private set; }

    /// <summary>True while the entry still "holds a place" in the queue.</summary>
    public bool IsActive => Status is WaitlistStatus.Waiting or WaitlistStatus.Offered;

    public static WaitlistEntry Join(Guid eventId, Guid ticketTypeId, Guid userId, int quantity, DateTime nowUtc)
    {
        if (quantity is < 1 or > MaxQuantity)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), $"You can wait for 1 to {MaxQuantity} tickets.");
        }

        return new WaitlistEntry
        {
            Id = Guid.NewGuid(),
            EventId = eventId,
            TicketTypeId = ticketTypeId,
            UserId = userId,
            Quantity = quantity,
            Status = WaitlistStatus.Waiting,
            CreatedAt = nowUtc
        };
    }

    /// <summary>Seats were held for this person in order <paramref name="orderId"/>.</summary>
    public void Offer(Guid orderId, DateTime nowUtc, DateTime expiresAtUtc)
    {
        if (Status != WaitlistStatus.Waiting)
        {
            throw new InvalidStateException($"Only waiting entries can get an offer (this one is {Status}).");
        }

        Status = WaitlistStatus.Offered;
        OfferOrderId = orderId;
        OfferedAt = nowUtc;
        OfferExpiresAt = expiresAtUtc;
    }

    /// <summary>The offered order was paid.</summary>
    public void Accept()
    {
        EnsureOffered();
        Status = WaitlistStatus.Accepted;
    }

    /// <summary>The offer ran out unpaid.</summary>
    public void Expire()
    {
        EnsureOffered();
        Status = WaitlistStatus.Expired;
    }

    /// <summary>The person left the queue, or cancelled the offered order.</summary>
    public void Cancel()
    {
        if (!IsActive)
        {
            throw new InvalidStateException($"This waitlist entry is already {Status}.");
        }

        Status = WaitlistStatus.Cancelled;
    }

    private void EnsureOffered()
    {
        if (Status != WaitlistStatus.Offered)
        {
            throw new InvalidStateException($"This waitlist entry has no open offer (it is {Status}).");
        }
    }
}
