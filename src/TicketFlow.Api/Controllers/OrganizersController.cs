using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TicketFlow.Api.Extensions;
using TicketFlow.Application.Organizers;

namespace TicketFlow.Api.Controllers;

/// <summary>
/// Endpoints for users who want to become event organizers.
/// [Authorize] = you must send a valid access token.
/// </summary>
[ApiController]
[Route("api/organizers")]
[Authorize]
public class OrganizersController : ControllerBase
{
    private readonly IOrganizerService _organizerService;

    public OrganizersController(IOrganizerService organizerService)
    {
        _organizerService = organizerService;
    }

    /// <summary>Apply to become an organizer. An admin must approve it.</summary>
    /// <response code="201">Application submitted (status Pending).</response>
    /// <response code="400">Missing/invalid organization name or phone.</response>
    /// <response code="409">You already applied.</response>
    [HttpPost("apply")]
    [ProducesResponseType(typeof(OrganizerRequestDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Apply(ApplyOrganizerRequest request, CancellationToken cancellationToken)
    {
        var result = await _organizerService.ApplyAsync(User.GetUserId(), request, cancellationToken);
        if (!result.Succeeded)
        {
            return this.Failure(result);
        }

        return StatusCode(StatusCodes.Status201Created, result.Value);
    }
}
