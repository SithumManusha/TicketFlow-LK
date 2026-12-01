namespace TicketFlow.Infrastructure.Identity;

/// <summary>
/// A refresh token record. The client keeps the RAW token; we only store its
/// SHA-256 hash, so a database leak does not let anyone log in.
/// Each token can be used once: refreshing revokes it and points
/// ReplacedByTokenHash at the new one ("rotation").
/// </summary>
public class RefreshToken
{
    public Guid Id { get; set; }

    /// <summary>The user this token belongs to (foreign key to AspNetUsers).</summary>
    public Guid UserId { get; set; }

    /// <summary>SHA-256 of the raw token, as 64 lowercase hex characters. Unique.</summary>
    public string TokenHash { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    /// <summary>After this moment the token can no longer be used (7 days after creation).</summary>
    public DateTime ExpiresAt { get; set; }

    /// <summary>When it was used, logged out or revoked. Null = still usable.</summary>
    public DateTime? RevokedAt { get; set; }

    /// <summary>Hash of the token that replaced this one during rotation (for auditing).</summary>
    public string? ReplacedByTokenHash { get; set; }
}
