namespace TicketFlow.Domain.Exceptions;

/// <summary>
/// Thrown by TicketType.Hold when a buyer asks for more seats than are left.
/// It carries the numbers so the API can say "Only 2 tickets left for VIP".
/// Inherits from InvalidStateException, so if nobody catches it the global
/// handler still answers 409 Conflict.
/// </summary>
public sealed class SoldOutException : InvalidStateException
{
    public SoldOutException(string ticketTypeName, int available, int requested)
        : base($"Only {available} tickets left for {ticketTypeName}.")
    {
        TicketTypeName = ticketTypeName;
        Available = available;
        Requested = requested;
    }

    public string TicketTypeName { get; }

    /// <summary>Seats that were still free when the request was checked.</summary>
    public int Available { get; }

    public int Requested { get; }
}
