namespace TicketFlow.Infrastructure.Identity;

/// <summary>
/// Strongly typed settings bound from the "Jwt" section of configuration.
/// Issuer/Audience/ExpiryMinutes live in appsettings.json; the secret Key
/// comes from user-secrets (dev) or environment variables (production).
/// </summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    /// <summary>Who created the token (our API).</summary>
    public string Issuer { get; set; } = string.Empty;

    /// <summary>Who the token is meant for (our client apps).</summary>
    public string Audience { get; set; } = string.Empty;

    /// <summary>Secret used to sign tokens with HMAC-SHA256. Must be at least 32 bytes. Never commit it.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>How long a token stays valid.</summary>
    public int ExpiryMinutes { get; set; } = 60;
}
