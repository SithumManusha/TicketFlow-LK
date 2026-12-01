using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using TicketFlow.Application.Abstractions;

namespace TicketFlow.Infrastructure.Identity;

/// <summary>
/// Builds signed JWT access tokens. A JWT has three parts: header.payload.signature.
/// The payload holds "claims" (facts about the user); the signature proves the
/// server created it, so the client cannot change their roles.
/// </summary>
public sealed class JwtTokenService : IJwtTokenService
{
    /// <summary>The claim name used for roles inside the token.</summary>
    public const string RoleClaimType = "role";

    private readonly JwtOptions _options;

    public JwtTokenService(IOptions<JwtOptions> options)
    {
        _options = options.Value;
    }

    public (string Token, DateTime ExpiresAtUtc) CreateToken(Guid userId, string email, string fullName, IEnumerable<string> roles)
    {
        var expiresAt = DateTime.UtcNow.AddMinutes(_options.ExpiryMinutes);

        // Claims = the information stored inside the token.
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),          // subject: the user's id
            new(JwtRegisteredClaimNames.Email, email),
            new(JwtRegisteredClaimNames.Name, fullName),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())  // unique token id
        };

        // One "role" claim per role, so [Authorize(Roles = "...")] works
        // (Program.cs sets RoleClaimType = "role" to match).
        claims.AddRange(roles.Select(role => new Claim(RoleClaimType, role)));

        // Sign with the secret key using HMAC-SHA256.
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.Key));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: expiresAt,
            signingCredentials: credentials);

        // Serialize to the compact "xxxxx.yyyyy.zzzzz" string the client stores.
        return (new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
    }
}
