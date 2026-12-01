namespace TicketFlow.Domain.Exceptions;

/// <summary>
/// Thrown when someone tries to do something that is not allowed in the
/// object's current state, e.g. approving a request that was already approved.
/// The API's GlobalExceptionHandler turns this into HTTP 409 Conflict.
/// Not sealed: more specific rule breaks (like SoldOutException) inherit from it.
/// </summary>
public class InvalidStateException : Exception
{
    public InvalidStateException(string message) : base(message)
    {
    }
}
