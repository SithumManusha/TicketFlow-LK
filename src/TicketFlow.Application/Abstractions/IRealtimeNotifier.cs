namespace TicketFlow.Application.Abstractions;

/// <summary>
/// Pushes live updates to browsers (seats left, check-in counts).
/// The Application/Infrastructure code only knows this interface; the API project
/// implements it with SignalR (SignalRRealtimeNotifier). Where no web clients exist
/// (e.g. a host without SignalR), the "do nothing" implementation below is used.
///
/// Implementations must NEVER throw: a failed live update must not undo a
/// reservation, payment or check-in that already succeeded.
/// </summary>
public interface IRealtimeNotifier
{
    /// <summary>Seats left for one ticket type changed (reserve / cancel / payment / expiry).</summary>
    Task SeatsChangedAsync(Guid eventId, Guid ticketTypeId, int available, CancellationToken cancellationToken = default);

    /// <summary>Someone was checked in at the gate.</summary>
    Task CheckInCountChangedAsync(Guid eventId, int count, CancellationToken cancellationToken = default);

    /// <summary>Tell ONE user (all their open tabs) that seats from the waitlist are held for them.</summary>
    Task WaitlistOfferAsync(Guid userId, Guid orderId, DateTime expiresAtUtc, CancellationToken cancellationToken = default);
}

/// <summary>An IRealtimeNotifier that does nothing (default until SignalR is registered).</summary>
public sealed class NullRealtimeNotifier : IRealtimeNotifier
{
    public Task SeatsChangedAsync(Guid eventId, Guid ticketTypeId, int available, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task CheckInCountChangedAsync(Guid eventId, int count, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task WaitlistOfferAsync(Guid userId, Guid orderId, DateTime expiresAtUtc, CancellationToken cancellationToken = default) => Task.CompletedTask;
}
