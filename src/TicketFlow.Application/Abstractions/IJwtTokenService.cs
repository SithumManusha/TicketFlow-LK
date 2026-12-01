namespace TicketFlow.Application.Abstractions;

/// <summary>
/// Creates signed JWT access tokens. Defined here (Application) and implemented
/// in Infrastructure, so it can be swapped or faked in tests.
/// </summary>
public interface IJwtTokenService
{
    /// <summary>Builds a token for the given user and returns it with its expiry time (UTC).</summary>
    (string Token, DateTime ExpiresAtUtc) CreateToken(Guid userId, string email, string fullName, IEnumerable<string> roles);
}
