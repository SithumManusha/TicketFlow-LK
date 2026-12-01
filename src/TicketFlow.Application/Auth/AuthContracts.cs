namespace TicketFlow.Application.Auth;

// "Contracts" = the shapes of data that come in and go out of the auth endpoints.
// Records are short immutable classes, ideal for request/response objects (DTOs).

/// <summary>Body of POST /api/auth/register.</summary>
public sealed record RegisterRequest(string Email, string Password, string FullName);

/// <summary>Body of POST /api/auth/login.</summary>
public sealed record LoginRequest(string Email, string Password);

/// <summary>What the client receives after a successful login.</summary>
/// <param name="AccessToken">The JWT. Send it as "Authorization: Bearer &lt;token&gt;".</param>
/// <param name="ExpiresAtUtc">When the token stops being valid.</param>
public sealed record AuthResponse(
    string AccessToken,
    DateTime ExpiresAtUtc,
    string Email,
    string FullName,
    IReadOnlyList<string> Roles);
