using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TicketFlow.Api.Extensions;
using TicketFlow.Application.Organizers;
using TicketFlow.Domain.Constants;
using TicketFlow.Domain.Enums;

namespace TicketFlow.Api.Controllers;

/// <summary>
/// Admin-only endpoints. [Authorize(Roles = Roles.Admin)] means the access token
/// must contain role=Admin; anyone else gets 403 Forbidden (401 if no token).
/// </summary>
[ApiController]
[Route("api/admin")]
[Authorize(Roles = Roles.Admin)]
public class AdminController : ControllerBase
{
    private readonly IOrganizerService _organizerService;

    public AdminController(IOrganizerService organizerService)
    {
        _organizerService = organizerService;
    }

    /// <summary>List organizer applications, e.g. ?status=Pending. Omit status to see all.</summary>
    [HttpGet("organizer-requests")]
    [ProducesResponseType(typeof(IReadOnlyList<OrganizerRequestDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListOrganizerRequests([FromQuery] OrganizerStatus? status, CancellationToken cancellationToken)
    {
        return Ok(await _organizerService.ListAsync(status, cancellationToken));
    }

    /// <summary>Approve a Pending application: grants the Organizer role and emails the user.</summary>
    /// <response code="200">Approved.</response>
    /// <response code="404">No application for that user.</response>
    /// <response code="409">The application is not Pending (already approved or rejected).</response>
    [HttpPost("organizer-requests/{userId:guid}/approve")]
    [ProducesResponseType(typeof(OrganizerRequestDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Approve(Guid userId, CancellationToken cancellationToken)
    {
        var result = await _organizerService.ApproveAsync(userId, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }

    /// <summary>Reject a Pending application with a reason and email the user.</summary>
    /// <response code="200">Rejected.</response>
    /// <response code="400">Reason missing.</response>
    /// <response code="404">No application for that user.</response>
    /// <response code="409">The application is not Pending.</response>
    [HttpPost("organizer-requests/{userId:guid}/reject")]
    [ProducesResponseType(typeof(OrganizerRequestDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reject(Guid userId, RejectOrganizerRequest request, CancellationToken cancellationToken)
    {
        var result = await _organizerService.RejectAsync(userId, request, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }
}
