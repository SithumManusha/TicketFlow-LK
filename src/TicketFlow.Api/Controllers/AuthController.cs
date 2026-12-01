using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TicketFlow.Api.Extensions;
using TicketFlow.Application.Auth;

namespace TicketFlow.Api.Controllers;

/// <summary>
/// Account endpoints: register, confirm email, login, refresh and logout.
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

    /// <summary>Create a new account (Attendee role) and send a confirmation email.</summary>
    /// <response code="201">Account created; check your inbox (Mailpit in development).</response>
    /// <response code="400">Validation failed (weak password, duplicate email, ...).</response>
    [HttpPost("register")]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken cancellationToken)
    {
        var result = await _authService.RegisterAsync(request, cancellationToken);
        if (!result.Succeeded)
        {
            return this.Failure(result);
        }

        return StatusCode(StatusCodes.Status201Created, new
        {
            id = result.Value,
            message = "Account created. Please check your email to confirm your address."
        });
    }

    /// <summary>The link inside the confirmation email points here.</summary>
    /// <response code="200">Email confirmed; you can log in now.</response>
    /// <response code="400">The link is invalid or expired.</response>
    [HttpGet("confirm-email")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ConfirmEmail([FromQuery] Guid userId, [FromQuery] string token, CancellationToken cancellationToken)
    {
        var result = await _authService.ConfirmEmailAsync(userId, token, cancellationToken);
        if (!result.Succeeded)
        {
            return this.Failure(result);
        }

        return Ok(new { message = "Email confirmed. You can now log in." });
    }

    /// <summary>Log in with email and password and receive an access token + refresh token.</summary>
    /// <response code="200">Login succeeded.</response>
    /// <response code="401">Wrong email or password.</response>
    /// <response code="403">Password correct, but the email is not confirmed yet.</response>
    [HttpPost("login")]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var result = await _authService.LoginAsync(request, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }

    /// <summary>Exchange a refresh token for a new token pair. Each refresh token works only once.</summary>
    /// <response code="200">New access token + new refresh token.</response>
    /// <response code="401">Unknown, expired, revoked or reused refresh token.</response>
    [HttpPost("refresh")]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh(RefreshTokenRequest request, CancellationToken cancellationToken)
    {
        var result = await _authService.RefreshAsync(request.RefreshToken, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }

    /// <summary>Log out: revokes the given refresh token. The access token simply expires.</summary>
    /// <response code="204">Logged out (also returned if the token was already revoked).</response>
    [Authorize]
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(RefreshTokenRequest request, CancellationToken cancellationToken)
    {
        await _authService.LogoutAsync(User.GetUserId(), request.RefreshToken, cancellationToken);
        return NoContent();
    }
}
