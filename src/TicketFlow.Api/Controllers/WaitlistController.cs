using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TicketFlow.Api.Extensions;
using TicketFlow.Application.Waitlist;

namespace TicketFlow.Api.Controllers;

/// <summary>
/// The waitlist for sold-out ticket types: join, see my place in line, leave.
/// When seats free up, the person at the front gets them held for 15 minutes
/// (a Pending order) and is told by email and a live banner in the app.
/// </summary>
[ApiController]
[Authorize]
public class WaitlistController : ControllerBase
{
    private readonly IWaitlistService _waitlist;

    public WaitlistController(IWaitlistService waitlist)
    {
        _waitlist = waitlist;
    }

    /// <summary>Join the waitlist for a sold-out ticket type.</summary>
    /// <response code="201">In line; the body includes my position.</response>
    /// <response code="409">Seats are still available, or I'm already in line.</response>
    [HttpPost("api/events/{eventId:guid}/waitlist")]
    [ProducesResponseType(typeof(WaitlistEntryDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Join(Guid eventId, JoinWaitlistRequest request, CancellationToken cancellationToken)
    {
        var result = await _waitlist.JoinAsync(User.GetUserId(), eventId, request, cancellationToken);
        return result.Succeeded ? StatusCode(StatusCodes.Status201Created, result.Value) : this.Failure(result);
    }

    /// <summary>My waitlist entries (position while waiting; order + deadline while offered).</summary>
    [HttpGet("api/me/waitlist")]
    [ProducesResponseType(typeof(IReadOnlyList<WaitlistEntryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Mine(CancellationToken cancellationToken) =>
        Ok(await _waitlist.ListMineAsync(User.GetUserId(), cancellationToken));

    /// <summary>Leave the waitlist.</summary>
    [HttpDelete("api/me/waitlist/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Leave(Guid id, CancellationToken cancellationToken)
    {
        var result = await _waitlist.LeaveAsync(User.GetUserId(), id, cancellationToken);
        return result.Succeeded ? NoContent() : this.Failure(result);
    }
}
