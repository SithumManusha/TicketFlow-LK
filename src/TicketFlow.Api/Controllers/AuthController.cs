using Microsoft.AspNetCore.Mvc;
using TicketFlow.Application.Auth;

namespace TicketFlow.Api.Controllers;

/// <summary>
/// Public endpoints for creating an account and logging in.
/// The controller stays thin: it only translates HTTP to IAuthService calls
/// and turns the result into the right status code.
/// </summary>
[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;

    public AuthController(IAuthService authService)
    {
        _authService = authService;
    }

    /// <summary>Create a new account (gets the Attendee role).</summary>
    /// <response code="201">Account created.</response>
    /// <response code="400">Validation failed (weak password, duplicate email, ...).</response>
    [HttpPost("register")]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken cancellationToken)
    {
        var result = await _authService.RegisterAsync(request, cancellationToken);

        if (!result.Succeeded)
        {
            // Put each Identity error into the standard ValidationProblem (400) format.
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError("Registration", error);
            }

            return ValidationProblem(ModelState);
        }

        return StatusCode(StatusCodes.Status201Created, new { id = result.Value });
    }

    /// <summary>Log in with email and password and receive a JWT.</summary>
    /// <response code="200">Login succeeded; the body contains the access token.</response>
    /// <response code="401">Wrong email or password.</response>
    [HttpPost("login")]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var result = await _authService.LoginAsync(request, cancellationToken);

        if (!result.Succeeded)
        {
            return Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Unauthorized",
                detail: result.Errors.FirstOrDefault());
        }

        return Ok(result.Value);
    }
}
