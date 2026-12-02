using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace TicketFlow.Api.Realtime;

/// <summary>
/// SignalR hub for PUBLIC live updates about an event (no login needed).
///
/// SignalR keeps a connection open between the browser and the server (WebSockets
/// when possible) so the SERVER can push messages the moment something happens,
/// instead of every browser asking "anything new?" every few seconds.
///
/// "Groups" are named lists of connections. A browser showing event X joins the
/// group "event-X"; when seats for event X change we send one message to that
/// group, and only those browsers receive it.
///
/// Messages sent to clients: SeatsChanged(eventId, ticketTypeId, available).
/// </summary>
[AllowAnonymous]
public sealed class EventsHub : Hub
{
    public static string GroupFor(Guid eventId) => $"event-{eventId}";

    /// <summary>Called by the browser when it opens an event page.</summary>
    public Task JoinEvent(Guid eventId) => Groups.AddToGroupAsync(Context.ConnectionId, GroupFor(eventId));

    /// <summary>Called when the browser leaves the page (groups are also cleaned up on disconnect).</summary>
    public Task LeaveEvent(Guid eventId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupFor(eventId));
}
