using TicketFlow.Application.Common;

namespace TicketFlow.Application.Auth;

/// <summary>
/// Account use cases: register, confirm email, login, refresh and logout.
/// The Application layer only defines this interface; the real implementation
/// (using ASP.NET Core Identity) lives in Infrastructure, so the core of the app
/// does not depend on Identity directly.
/// </summary>
public interface IAuthService
{
    /// <summary>Creates a new user (Attendee role) and emails a confirmation link. Returns the new user's id.</summary>
    Task<Result<Guid>> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default);

    /// <summary>Sends a new confirmation email, but only if the account exists and is unconfirmed.</summary>
    Task ResendConfirmationAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>Marks the email as confirmed if the token from the email link is valid.</summary>
    Task<Result<bool>> ConfirmEmailAsync(Guid userId, string encodedToken, CancellationToken cancellationToken = default);

    /// <summary>Checks the email/password and, if valid and confirmed, returns an access + refresh token pair.</summary>
    Task<Result<AuthResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default);

    /// <summary>Swaps a valid refresh token for a brand-new token pair (the old refresh token stops working).</summary>
    Task<Result<AuthResponse>> RefreshAsync(string refreshToken, CancellationToken cancellationToken = default);

    /// <summary>Revokes the given refresh token if it belongs to the user.</summary>
    Task LogoutAsync(Guid userId, string refreshToken, CancellationToken cancellationToken = default);
}
