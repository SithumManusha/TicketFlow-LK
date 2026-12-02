using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using TicketFlow.Api.Extensions;
using TicketFlow.Application.CheckIns;
using TicketFlow.Domain.Constants;

namespace TicketFlow.Api.Realtime;

/// <summary>
/// SignalR hub for the organizer's live check-in counter. Needs a login (the JWT
/// is sent as ?access_token=... because browsers can't add headers to WebSockets,
/// see OnMessageReceived in Program.cs).
///
/// Messages sent to clients: CheckInCountChanged(eventId, count).
/// </summary>
[Authorize(Roles = $"{Roles.Organizer},{Roles.Admin}")]
public sealed class CheckInsHub : Hub
{
    private readonly ICheckInService _checkIns;

    public CheckInsHub(ICheckInService checkIns)
    {
        _checkIns = checkIns;
    }

    public static string GroupFor(Guid eventId) => $"checkins-{eventId}";

    /// <summary>
    /// Start receiving the counter for one event. Only that event's organizer (or an
    /// admin) may join; anyone else gets an error instead of the numbers.
    /// Returns the current count so the page can show it immediately.
    /// </summary>
    public async Task<int> JoinEvent(Guid eventId)
    {
        var user = Context.User!;
        var isAdmin = user.IsInRole(Roles.Admin);

        var count = await _checkIns.GetCountForOrganizerAsync(user.GetUserId(), eventId, Context.ConnectionAborted);
        if (!count.Succeeded && !isAdmin)
        {
            throw new HubException("You can only follow check-ins for your own events.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, GroupFor(eventId));
        return count.Value?.CheckedIn ?? 0;
    }

    public Task LeaveEvent(Guid eventId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupFor(eventId));
}
