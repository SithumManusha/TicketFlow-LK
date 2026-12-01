using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace TicketFlow.Infrastructure.Identity;

/// <summary>
/// Helpers to create refresh tokens and hash them.
/// - Generate(): 64 cryptographically random bytes, Base64Url-encoded (safe in JSON/URLs).
/// - Hash(): SHA-256 as lowercase hex. The same input always gives the same hash,
///   so we can look a token up by its hash without ever storing the raw value.
/// </summary>
public static class RefreshTokenHasher
{
    /// <summary>Creates a new random raw refresh token.</summary>
    public static string Generate()
    {
        var bytes = RandomNumberGenerator.GetBytes(64);
        return WebEncoders.Base64UrlEncode(bytes);
    }

    /// <summary>Returns the SHA-256 hash of the raw token as 64 lowercase hex characters.</summary>
    public static string Hash(string rawToken)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
