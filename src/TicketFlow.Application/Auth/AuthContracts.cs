namespace TicketFlow.Application.Auth;

// "Contracts" = the shapes of data that come in and go out of the auth endpoints.
// Records are short immutable classes, ideal for request/response objects (DTOs).

/// <summary>Body of POST /api/auth/register.</summary>
public sealed record RegisterRequest(string Email, string Password, string FullName);

/// <summary>Body of POST /api/auth/login.</summary>
public sealed record LoginRequest(string Email, string Password);

/// <summary>Body of POST /api/auth/resend-confirmation.</summary>
public sealed record ResendConfirmationRequest(string Email);

/// <summary>Response of GET /api/auth/me: who the access token belongs to.</summary>
public sealed record CurrentUserDto(Guid Id, string Email, string Name, IReadOnlyList<string> Roles);

/// <summary>Body of POST /api/auth/refresh and POST /api/auth/logout.</summary>
public sealed record RefreshTokenRequest(string RefreshToken);

/// <summary>What the client receives after a successful login or refresh.</summary>
/// <param name="AccessToken">Short-lived JWT. Send it as "Authorization: Bearer &lt;token&gt;".</param>
/// <param name="ExpiresAtUtc">When the access token stops being valid.</param>
/// <param name="RefreshToken">Long-lived secret used once to get a new token pair from /api/auth/refresh.</param>
/// <param name="RefreshTokenExpiresAtUtc">When the refresh token stops being valid.</param>
public sealed record AuthResponse(
    string AccessToken,
    DateTime ExpiresAtUtc,
    string RefreshToken,
    DateTime RefreshTokenExpiresAtUtc,
    string Email,
    string FullName,
    IReadOnlyList<string> Roles);
