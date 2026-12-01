namespace TicketFlow.Domain.Entities;

/// <summary>
/// One line of an order: "2 x VIP at LKR 7,500". The unit price is copied from
/// the ticket type at the moment of ordering, so later price changes don't
/// change what this buyer pays.
/// </summary>
public class OrderItem
{
    // For EF Core only.
    private OrderItem()
    {
    }

    internal OrderItem(Guid orderId, Guid ticketTypeId, int quantity, decimal unitPriceLkr)
    {
        Id = Guid.NewGuid();
        OrderId = orderId;
        TicketTypeId = ticketTypeId;
        Quantity = quantity;
        UnitPriceLkr = unitPriceLkr;
    }

    public Guid Id { get; private set; }

    public Guid OrderId { get; private set; }

    public Guid TicketTypeId { get; private set; }

    public int Quantity { get; private set; }

    /// <summary>Price of ONE ticket when the order was made (from the database, never from the client).</summary>
    public decimal UnitPriceLkr { get; private set; }

    /// <summary>Quantity x unit price (calculated, not stored).</summary>
    public decimal LineTotalLkr => Quantity * UnitPriceLkr;
}
