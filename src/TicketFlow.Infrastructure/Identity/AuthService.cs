using Microsoft.AspNetCore.Identity;
using TicketFlow.Application.Abstractions;
using TicketFlow.Application.Auth;
using TicketFlow.Domain.Constants;

namespace TicketFlow.Infrastructure.Identity;

/// <summary>
/// Implements register/login using ASP.NET Core Identity's UserManager,
/// which handles password hashing, validation rules and lockout for us.
/// </summary>
public sealed class AuthService : IAuthService
{
    // Same message for "no such email" and "wrong password", so attackers
    // cannot find out which emails are registered.
    private const string InvalidCredentials = "Invalid email or password.";

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IJwtTokenService _jwtTokenService;

    public AuthService(UserManager<ApplicationUser> userManager, IJwtTokenService jwtTokenService)
    {
        _userManager = userManager;
        _jwtTokenService = jwtTokenService;
    }

    public async Task<AuthResult<Guid>> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.FullName))
        {
            return AuthResult<Guid>.Failure("Full name is required.");
        }

        var user = new ApplicationUser
        {
            UserName = request.Email,   // we log in by email, so use it as the user name too
            Email = request.Email,
            FullName = request.FullName.Trim(),
            CreatedAt = DateTime.UtcNow
        };

        // CreateAsync validates the password rules + unique email, then hashes the password.
        var created = await _userManager.CreateAsync(user, request.Password);
        if (!created.Succeeded)
        {
            return AuthResult<Guid>.Failure(created.Errors.Select(e => e.Description));
        }

        // Every self-registered user starts as an Attendee.
        var roleAdded = await _userManager.AddToRoleAsync(user, Roles.Attendee);
        if (!roleAdded.Succeeded)
        {
            return AuthResult<Guid>.Failure(roleAdded.Errors.Select(e => e.Description));
        }

        return AuthResult<Guid>.Success(user.Id);
    }

    public async Task<AuthResult<AuthResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user is null)
        {
            return AuthResult<AuthResponse>.Failure(InvalidCredentials);
        }

        // Too many wrong passwords recently? Refuse (with the same generic message).
        if (await _userManager.IsLockedOutAsync(user))
        {
            return AuthResult<AuthResponse>.Failure(InvalidCredentials);
        }

        if (!await _userManager.CheckPasswordAsync(user, request.Password))
        {
            // Counts the failure; after too many, Identity locks the account for a while.
            await _userManager.AccessFailedAsync(user);
            return AuthResult<AuthResponse>.Failure(InvalidCredentials);
        }

        // Successful login clears the failure counter.
        await _userManager.ResetAccessFailedCountAsync(user);

        var roles = (await _userManager.GetRolesAsync(user)).ToList();
        var (token, expiresAt) = _jwtTokenService.CreateToken(user.Id, user.Email!, user.FullName, roles);

        return AuthResult<AuthResponse>.Success(new AuthResponse(token, expiresAt, user.Email!, user.FullName, roles));
    }
}
