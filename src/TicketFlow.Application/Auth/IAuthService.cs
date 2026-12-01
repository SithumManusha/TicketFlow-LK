namespace TicketFlow.Application.Auth;

/// <summary>
/// Registration and login use cases. The Application layer only defines this
/// interface; the real implementation (using ASP.NET Core Identity) lives in
/// Infrastructure, so the core of the app does not depend on Identity directly.
/// </summary>
public interface IAuthService
{
    /// <summary>Creates a new user with the Attendee role. Returns the new user's id.</summary>
    Task<AuthResult<Guid>> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default);

    /// <summary>Checks the email/password and, if valid, returns a JWT.</summary>
    Task<AuthResult<AuthResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default);
}
