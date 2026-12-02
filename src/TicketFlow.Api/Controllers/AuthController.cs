using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TicketFlow.Api.Security;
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
    [EnableRateLimiting(RateLimitingSetup.Register)] // stops sign-up spam from one IP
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

    /// <summary>Send the confirmation email again (e.g. the first one expired or got lost).</summary>
    /// <response code="200">Always the same message, whether or not the email exists, so this
    /// endpoint can't be used to find out who has an account.</response>
    [HttpPost("resend-confirmation")]
    [EnableRateLimiting(RateLimitingSetup.ResendConfirmation)] // stops using us to email-bomb someone
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> ResendConfirmation(ResendConfirmationRequest request, CancellationToken cancellationToken)
    {
        await _authService.ResendConfirmationAsync(request.Email, cancellationToken);
        return Ok(new { message = "If an unconfirmed account exists for that email, a new confirmation link has been sent." });
    }

    /// <summary>Who am I? Returns the details stored inside your access token.</summary>
    /// <response code="200">Your id, email, name and roles.</response>
    /// <response code="401">No token, or the token is invalid/expired.</response>
    [Authorize]
    [HttpGet("me")]
    [ProducesResponseType(typeof(CurrentUserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public IActionResult Me()
    {
        // We read the short JWT claim names ("sub", "email", "name", "role").
        // Why not User.FindFirst(ClaimTypes.NameIdentifier)? By default ASP.NET Core
        // RENAMES incoming JWT claims ("sub" -> ClaimTypes.NameIdentifier, a long URI).
        // In Program.cs we set options.MapInboundClaims = false, which turns that
        // renaming off, so the claim stays "sub" and ClaimTypes.NameIdentifier is empty.
        var dto = new CurrentUserDto(
            User.GetUserId(),
            User.FindFirstValue("email") ?? string.Empty,
            User.FindFirstValue("name") ?? string.Empty,
            User.FindAll("role").Select(c => c.Value).ToList());

        return Ok(dto);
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
    [EnableRateLimiting(RateLimitingSetup.Login)] // stops password guessing (plus Identity's account lockout)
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
    [EnableRateLimiting(RateLimitingSetup.Refresh)]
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
