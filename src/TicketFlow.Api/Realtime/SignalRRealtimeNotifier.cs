using Microsoft.AspNetCore.SignalR;
using TicketFlow.Application.Abstractions;

namespace TicketFlow.Api.Realtime;

/// <summary>
/// IRealtimeNotifier implemented with SignalR. IHubContext lets code OUTSIDE a hub
/// (services, background jobs) send messages to connected browsers.
///
/// Every method swallows and logs errors: a broken live update must never turn a
/// successful reservation, payment or check-in into a failed request.
/// </summary>
public sealed class SignalRRealtimeNotifier : IRealtimeNotifier
{
    private readonly IHubContext<EventsHub> _events;
    private readonly IHubContext<CheckInsHub> _checkIns;
    private readonly ILogger<SignalRRealtimeNotifier> _logger;

    public SignalRRealtimeNotifier(
        IHubContext<EventsHub> events,
        IHubContext<CheckInsHub> checkIns,
        ILogger<SignalRRealtimeNotifier> logger)
    {
        _events = events;
        _checkIns = checkIns;
        _logger = logger;
    }

    public async Task SeatsChangedAsync(Guid eventId, Guid ticketTypeId, int available, CancellationToken cancellationToken = default)
    {
        try
        {
            await _events.Clients.Group(EventsHub.GroupFor(eventId))
                .SendAsync("SeatsChanged", eventId, ticketTypeId, available, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not broadcast SeatsChanged for event {EventId}", eventId);
        }
    }

    public async Task CheckInCountChangedAsync(Guid eventId, int count, CancellationToken cancellationToken = default)
    {
        try
        {
            await _checkIns.Clients.Group(CheckInsHub.GroupFor(eventId))
                .SendAsync("CheckInCountChanged", eventId, count, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not broadcast CheckInCountChanged for event {EventId}", eventId);
        }
    }
}
