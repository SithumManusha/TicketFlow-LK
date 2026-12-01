using System.Net;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TicketFlow.Application.Abstractions;
using TicketFlow.Application.Auth;
using TicketFlow.Application.Common;
using TicketFlow.Domain.Constants;
using TicketFlow.Infrastructure.Email;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.Identity;

/// <summary>
/// Implements register / confirm-email / login / refresh / logout using
/// ASP.NET Core Identity's UserManager (password hashing, validation, lockout,
/// email tokens) plus our own refresh_tokens table.
/// </summary>
public sealed class AuthService : IAuthService
{
    // Same message for "no such email" and "wrong password", so attackers
    // cannot find out which emails are registered.
    private const string InvalidCredentials = "Invalid email or password.";
    private const string InvalidRefreshToken = "Invalid or expired refresh token.";

    /// <summary>How long a refresh token stays valid.</summary>
    private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(7);

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IJwtTokenService _jwtTokenService;
    private readonly IEmailSender _emailSender;
    private readonly AppDbContext _db;
    private readonly EmailOptions _emailOptions;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        UserManager<ApplicationUser> userManager,
        IJwtTokenService jwtTokenService,
        IEmailSender emailSender,
        AppDbContext db,
        IOptions<EmailOptions> emailOptions,
        ILogger<AuthService> logger)
    {
        _userManager = userManager;
        _jwtTokenService = jwtTokenService;
        _emailSender = emailSender;
        _db = db;
        _emailOptions = emailOptions.Value;
        _logger = logger;
    }

    // ---------------------------------------------------------------- Register

    public async Task<Result<Guid>> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.FullName))
        {
            return Result<Guid>.Failure(ErrorType.Validation, "Full name is required.");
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
            return Result<Guid>.Failure(ErrorType.Validation, created.Errors.Select(e => e.Description));
        }

        // Every self-registered user starts as an Attendee.
        var roleAdded = await _userManager.AddToRoleAsync(user, Roles.Attendee);
        if (!roleAdded.Succeeded)
        {
            return Result<Guid>.Failure(ErrorType.Validation, roleAdded.Errors.Select(e => e.Description));
        }

        await SendConfirmationEmailAsync(user, cancellationToken);

        return Result<Guid>.Success(user.Id);
    }

    // ----------------------------------------------------- Resend confirmation

    public async Task ResendConfirmationAsync(string email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return;
        }

        // Only send if the account exists AND is not confirmed yet. The controller
        // always answers with the same message, so callers can't use this endpoint
        // to discover which emails are registered.
        var user = await _userManager.FindByEmailAsync(email.Trim());
        if (user is null || user.EmailConfirmed)
        {
            return;
        }

        await SendConfirmationEmailAsync(user, cancellationToken);
    }

    /// <summary>
    /// Shared by RegisterAsync and ResendConfirmationAsync.
    /// Emails a link like /api/auth/confirm-email?userId=...&amp;token=...
    /// If sending fails we only log it: the account is already created and the
    /// email can be re-sent later (background jobs with retries come on Day 20).
    /// </summary>
    private async Task SendConfirmationEmailAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        try
        {
            // Identity creates a signed, time-limited token. It contains characters like
            // '+' and '/', so we Base64Url-encode it to make it safe inside a URL.
            var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);
            var encodedToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

            var link = $"{_emailOptions.ApiBaseUrl.TrimEnd('/')}/api/auth/confirm-email" +
                       $"?userId={user.Id}&token={encodedToken}";

            var html =
                $"<p>Hi {WebUtility.HtmlEncode(user.FullName)},</p>" +
                "<p>Welcome to TicketFlow LK! Please confirm your email address:</p>" +
                $"<p><a href=\"{WebUtility.HtmlEncode(link)}\">Confirm my email</a></p>" +
                "<p>If you did not create this account, you can ignore this email.</p>";

            await _emailSender.SendAsync(user.Email!, "Confirm your TicketFlow LK account", html, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send confirmation email to user {UserId}", user.Id);
        }
    }

    // ----------------------------------------------------------- Confirm email

    public async Task<Result<bool>> ConfirmEmailAsync(Guid userId, string encodedToken, CancellationToken cancellationToken = default)
    {
        const string invalidLink = "The confirmation link is invalid or has expired.";

        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null || string.IsNullOrWhiteSpace(encodedToken))
        {
            return Result<bool>.Failure(ErrorType.Validation, invalidLink);
        }

        string token;
        try
        {
            // Reverse the Base64Url encoding we did when building the link.
            token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(encodedToken));
        }
        catch (FormatException)
        {
            return Result<bool>.Failure(ErrorType.Validation, invalidLink);
        }

        var confirmed = await _userManager.ConfirmEmailAsync(user, token);
        return confirmed.Succeeded
            ? Result<bool>.Success(true)
            : Result<bool>.Failure(ErrorType.Validation, invalidLink);
    }

    // ------------------------------------------------------------------- Login

    public async Task<Result<AuthResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user is null)
        {
            return Result<AuthResponse>.Failure(ErrorType.Unauthorized, InvalidCredentials);
        }

        // Too many wrong passwords recently? Refuse (with the same generic message).
        if (await _userManager.IsLockedOutAsync(user))
        {
            return Result<AuthResponse>.Failure(ErrorType.Unauthorized, InvalidCredentials);
        }

        if (!await _userManager.CheckPasswordAsync(user, request.Password))
        {
            // Counts the failure; after too many, Identity locks the account for a while.
            await _userManager.AccessFailedAsync(user);
            return Result<AuthResponse>.Failure(ErrorType.Unauthorized, InvalidCredentials);
        }

        // Only AFTER the password is correct do we reveal that the email is unconfirmed,
        // so this message can't be used to discover which emails are registered.
        if (_userManager.Options.SignIn.RequireConfirmedEmail && !user.EmailConfirmed)
        {
            return Result<AuthResponse>.Failure(ErrorType.Forbidden, "Please confirm your email first.");
        }

        // Successful login clears the failure counter.
        await _userManager.ResetAccessFailedCountAsync(user);

        var response = await IssueTokensAsync(user, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<AuthResponse>.Success(response);
    }

    // ----------------------------------------------------------------- Refresh

    public async Task<Result<AuthResponse>> RefreshAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return Result<AuthResponse>.Failure(ErrorType.Unauthorized, InvalidRefreshToken);
        }

        var now = DateTime.UtcNow;
        var hash = RefreshTokenHasher.Hash(refreshToken);
        var stored = await _db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);

        // Unknown token.
        if (stored is null)
        {
            return Result<AuthResponse>.Failure(ErrorType.Unauthorized, InvalidRefreshToken);
        }

        // REUSE DETECTION: a token that was already used/revoked is being presented again.
        // That means it was probably stolen, so we log the user out everywhere.
        if (stored.RevokedAt is not null)
        {
            await RevokeAllActiveTokensAsync(stored.UserId, now, cancellationToken);
            _logger.LogWarning("Refresh token reuse detected for user {UserId}; all sessions revoked.", stored.UserId);
            return Result<AuthResponse>.Failure(ErrorType.Unauthorized, InvalidRefreshToken);
        }

        // Expired token.
        if (stored.ExpiresAt <= now)
        {
            return Result<AuthResponse>.Failure(ErrorType.Unauthorized, InvalidRefreshToken);
        }

        var user = await _userManager.FindByIdAsync(stored.UserId.ToString());
        if (user is null || await _userManager.IsLockedOutAsync(user))
        {
            return Result<AuthResponse>.Failure(ErrorType.Unauthorized, InvalidRefreshToken);
        }

        // ROTATION: create the new pair (roles are re-read from the database, so a
        // newly granted role such as Organizer appears in the new access token).
        var response = await IssueTokensAsync(user, cancellationToken);
        var newHash = RefreshTokenHasher.Hash(response.RefreshToken);

        // Revoke the old token with a conditional UPDATE ("... WHERE RevokedAt IS NULL").
        // If two requests race with the same token, only one of them can win;
        // the loser is treated as reuse.
        var updated = await _db.RefreshTokens
            .Where(t => t.Id == stored.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.RevokedAt, now)
                .SetProperty(t => t.ReplacedByTokenHash, newHash), cancellationToken);

        if (updated == 0)
        {
            _db.ChangeTracker.Clear(); // drop the new token we were about to save
            await RevokeAllActiveTokensAsync(stored.UserId, now, cancellationToken);
            return Result<AuthResponse>.Failure(ErrorType.Unauthorized, InvalidRefreshToken);
        }

        await _db.SaveChangesAsync(cancellationToken); // saves the new refresh token
        return Result<AuthResponse>.Success(response);
    }

    // ------------------------------------------------------------------ Logout

    public async Task LogoutAsync(Guid userId, string refreshToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return;
        }

        var hash = RefreshTokenHasher.Hash(refreshToken);

        // Only revoke the token if it belongs to the logged-in user and is still active.
        await _db.RefreshTokens
            .Where(t => t.TokenHash == hash && t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTime.UtcNow), cancellationToken);
    }

    // ----------------------------------------------------------------- Helpers

    /// <summary>
    /// Creates a new access token + refresh token for the user. The refresh token
    /// row is ADDED to the DbContext; the caller decides when to SaveChanges.
    /// </summary>
    private async Task<AuthResponse> IssueTokensAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var roles = (await _userManager.GetRolesAsync(user)).ToList();
        var (accessToken, accessExpiresAt) = _jwtTokenService.CreateToken(user.Id, user.Email!, user.FullName, roles);

        var now = DateTime.UtcNow;
        var rawRefreshToken = RefreshTokenHasher.Generate();
        var refreshExpiresAt = now.Add(RefreshTokenLifetime);

        // Store only the hash; the raw value goes to the client once and is never saved.
        _db.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = RefreshTokenHasher.Hash(rawRefreshToken),
            CreatedAt = now,
            ExpiresAt = refreshExpiresAt
        });

        return new AuthResponse(accessToken, accessExpiresAt, rawRefreshToken, refreshExpiresAt,
            user.Email!, user.FullName, roles);
    }

    /// <summary>Revokes every still-active refresh token of a user (logs them out everywhere).</summary>
    private Task<int> RevokeAllActiveTokensAsync(Guid userId, DateTime now, CancellationToken cancellationToken) =>
        _db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);
}
