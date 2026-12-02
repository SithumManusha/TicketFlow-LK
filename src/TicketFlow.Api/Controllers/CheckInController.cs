using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TicketFlow.Api.Security;
using TicketFlow.Api.Extensions;
using TicketFlow.Application.CheckIns;
using TicketFlow.Domain.Constants;

namespace TicketFlow.Api.Controllers;

/// <summary>
/// Gate scanning. Only gate staff, organizers and admins can call it at all;
/// the service then checks they're allowed for the specific event.
/// </summary>
[ApiController]
[Route("api/checkin")]
[Authorize(Roles = $"{Roles.GateStaff},{Roles.Organizer},{Roles.Admin}")]
[EnableRateLimiting(RateLimitingSetup.CheckIn)] // generous: a busy gate scans a ticket every second
public class CheckInController : ControllerBase
{
    private readonly ICheckInService _checkIns;

    public CheckInController(ICheckInService checkIns)
    {
        _checkIns = checkIns;
    }

    /// <summary>
    /// Check in a scanned ticket. Always 200: the "result" field says what the
    /// scanner should show (Valid / AlreadyUsed / Invalid / WrongEvent / NotAllowed).
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(CheckInResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> CheckIn(CheckInRequest request, CancellationToken cancellationToken) =>
        Ok(await _checkIns.CheckInAsync(User.GetUserId(), User.IsInRole(Roles.Admin), request, cancellationToken));

    /// <summary>Events I can scan tickets for (for the scanner page's event picker).</summary>
    [HttpGet("events")]
    [ProducesResponseType(typeof(IReadOnlyList<ScannableEventDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ScannableEvents(CancellationToken cancellationToken) =>
        Ok(await _checkIns.ListScannableEventsAsync(User.GetUserId(), User.IsInRole(Roles.Admin), cancellationToken));
}
