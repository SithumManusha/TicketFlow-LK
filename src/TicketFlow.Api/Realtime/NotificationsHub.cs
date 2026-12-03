using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace TicketFlow.Api.Realtime;

/// <summary>
/// SignalR hub for PRIVATE messages to one logged-in user (e.g. "your waitlist seats
/// are ready"). The browser connects with its access token; SignalR then knows the
/// user id of the connection (see SubClaimUserIdProvider), and the server can send to
/// Clients.User(id), which reaches every tab that user has open.
///
/// Messages sent to clients: WaitlistOffer(orderId, expiresAtUtc).
/// </summary>
[Authorize]
public sealed class NotificationsHub : Hub
{
}

/// <summary>
/// Tells SignalR which claim holds the user id. Our JWTs keep it in "sub" (see
/// ClaimsPrincipal.GetUserId), so Clients.User(userId) matches the same id.
/// </summary>
public sealed class SubClaimUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) =>
        connection.User?.FindFirstValue("sub") ?? connection.User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
