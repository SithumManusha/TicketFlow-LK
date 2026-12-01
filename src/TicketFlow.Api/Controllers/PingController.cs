using Microsoft.AspNetCore.Mvc;

namespace TicketFlow.Api.Controllers;

/// <summary>
/// The simplest possible endpoint: a health check. Monitoring tools (and you)
/// can call GET /api/ping to see whether the API is up.
/// </summary>
[ApiController]
[Route("api/ping")]
public class PingController : ControllerBase
{
    /// <summary>Returns {"status":"ok","time":"&lt;current UTC time&gt;"}.</summary>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult Get() => Ok(new { status = "ok", time = DateTime.UtcNow });
}
