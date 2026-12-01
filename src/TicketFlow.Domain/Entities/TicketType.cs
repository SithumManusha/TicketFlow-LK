using TicketFlow.Domain.Exceptions;

namespace TicketFlow.Domain.Entities;

/// <summary>
/// A kind of ticket for an event, e.g. "VIP" for LKR 7,500 with 100 seats.
/// Sold = tickets already paid for; Held = seats temporarily reserved during
/// checkout. Available seats = Capacity - Sold - Held.
/// Ticket types are created through Event.AddTicketType so the event's rules apply.
/// </summary>
public class TicketType
{
    // For EF Core only.
    private TicketType()
    {
    }

    // "internal": only code in the Domain project (i.e. Event) can create one.
    internal TicketType(Guid eventId, string name, decimal priceLkr, int capacity)
    {
        Id = Guid.NewGuid();
        EventId = eventId;
        Name = name.Trim();
        PriceLkr = priceLkr;
        Capacity = capacity;
    }

    public Guid Id { get; private set; }

    public Guid EventId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    /// <summary>Price in Sri Lankan Rupees (stored as decimal(10,2)).</summary>
    public decimal PriceLkr { get; private set; }

    /// <summary>Total number of tickets of this type.</summary>
    public int Capacity { get; private set; }

    /// <summary>Tickets already sold (paid).</summary>
    public int Sold { get; private set; }

    /// <summary>Seats held for buyers who are still checking out.</summary>
    public int Held { get; private set; }

    /// <summary>
    /// Concurrency token, mapped to PostgreSQL's hidden "xmin" column (see
    /// TicketTypeConfiguration). It changes on every update, so EF Core can detect
    /// when two people changed the same row at the same time.
    /// </summary>
    public uint Version { get; private set; }

    /// <summary>Seats still free to buy.</summary>
    public int Available => Capacity - Sold - Held;

    /// <summary>
    /// Change name/price/capacity. The new capacity can never be smaller than the
    /// seats already sold or held, otherwise we would have sold more than exist.
    /// </summary>
    public void UpdateDetails(string name, decimal priceLkr, int capacity)
    {
        if (capacity < Sold + Held)
        {
            throw new InvalidStateException(
                $"Capacity cannot be lower than the {Sold + Held} tickets already sold or held.");
        }

        Name = name.Trim();
        PriceLkr = priceLkr;
        Capacity = capacity;
    }

    /// <summary>
    /// Reserve seats while a buyer checks out (a "hold"). The most important rule
    /// in the whole system: never hold more than is available.
    /// NOTE: this only changes the C# object. Two requests can each load the row,
    /// each see "2 left" and each hold 2. What stops that is the concurrency token
    /// (Version/xmin): only the first SaveChanges succeeds, the second gets
    /// DbUpdateConcurrencyException and BookingService retries with fresh numbers.
    /// </summary>
    /// <exception cref="SoldOutException">Not enough seats left.</exception>
    public void Hold(int quantity)
    {
        if (quantity <= 0)
        {
            throw new InvalidStateException("Quantity to hold must be at least 1.");
        }

        if (quantity > Available)
        {
            throw new SoldOutException(Name, Available, quantity);
        }

        Held += quantity;
    }

    /// <summary>
    /// The buyer paid: their held seats become sold seats (Held -= qty, Sold += qty).
    /// Available doesn't change, because the seats were already taken by the hold.
    /// </summary>
    public void ConfirmSale(int quantity)
    {
        if (quantity <= 0)
        {
            throw new InvalidStateException("Quantity to confirm must be at least 1.");
        }

        if (quantity > Held)
        {
            throw new InvalidStateException($"Cannot confirm {quantity} seats: only {Held} are held for {Name}.");
        }

        Held -= quantity;
        Sold += quantity;
    }

    /// <summary>
    /// Give held seats back (order cancelled or hold expired). Held can never go below zero.
    /// </summary>
    public void Release(int quantity)
    {
        if (quantity <= 0)
        {
            throw new InvalidStateException("Quantity to release must be at least 1.");
        }

        if (quantity > Held)
        {
            throw new InvalidStateException($"Cannot release {quantity} seats: only {Held} are held for {Name}.");
        }

        Held -= quantity;
    }
}
