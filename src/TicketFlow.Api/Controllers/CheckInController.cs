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
    private readonly IOfflineCheckInService _offline;

    public CheckInController(ICheckInService checkIns, IOfflineCheckInService offline)
    {
        _checkIns = checkIns;
        _offline = offline;
    }

    /// <summary>
    /// The offline manifest for one event: a SHA-256 hash of every ticket code plus its
    /// type, holder initials and status (never the codes or the signing key).
    /// Supports ETag / If-None-Match: if nothing changed since the scanner's copy, 304.
    /// </summary>
    /// <response code="200">The manifest (ETag header = its version).</response>
    /// <response code="304">The scanner's copy is still current.</response>
    /// <response code="404">Not an event this user may scan.</response>
    [HttpGet("events/{eventId:guid}/manifest")]
    [ProducesResponseType(typeof(CheckInManifestDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Manifest(Guid eventId, CancellationToken cancellationToken)
    {
        var result = await _offline.GetManifestAsync(User.GetUserId(), User.IsInRole(Roles.Admin), eventId, cancellationToken);
        if (!result.Succeeded)
        {
            return this.Failure(result);
        }

        var etag = $"\"{result.Value!.Version}\"";
        // "private": only this staff member's browser may keep it, never a shared proxy.
        // "no-cache": the browser must ask us (with If-None-Match) before re-using its copy.
        Response.Headers.CacheControl = "private, no-cache";
        Response.Headers.ETag = etag;
        if (Request.Headers.IfNoneMatch.Any(v => v is not null && v.Split(',').Select(s => s.Trim()).Contains(etag)))
        {
            return StatusCode(StatusCodes.Status304NotModified);
        }

        return Ok(result.Value);
    }

    /// <summary>
    /// Upload scans made while offline. Safe to repeat. The earliest scan of a ticket
    /// wins; any other scan of the same ticket comes back as a Conflict.
    /// </summary>
    [HttpPost("sync")]
    [ProducesResponseType(typeof(CheckInSyncResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Sync(CheckInSyncRequest request, CancellationToken cancellationToken)
    {
        var result = await _offline.SyncAsync(User.GetUserId(), User.IsInRole(Roles.Admin), request, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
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
