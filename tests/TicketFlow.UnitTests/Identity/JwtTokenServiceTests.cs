using System.IdentityModel.Tokens.Jwt;
using FluentAssertions;
using Microsoft.Extensions.Options;
using TicketFlow.Domain.Constants;
using TicketFlow.Infrastructure.Identity;

namespace TicketFlow.UnitTests.Identity;

/// <summary>
/// Checks that JwtTokenService puts the right information into the token.
/// No database or web server is needed: we create the service directly
/// with test settings and read the token back.
/// </summary>
public class JwtTokenServiceTests
{
    // Test-only settings. The key is fake and only used inside this test.
    private static readonly JwtOptions TestOptions = new()
    {
        Issuer = "TicketFlow",
        Audience = "TicketFlow.Client",
        Key = "unit-test-signing-key-that-is-at-least-32-bytes-long!",
        ExpiryMinutes = 60
    };

    [Fact]
    public void CreateToken_ContainsUserClaimsRolesIssuerAndAudience()
    {
        // Arrange
        var service = new JwtTokenService(Options.Create(TestOptions));
        var userId = Guid.NewGuid();

        // Act
        var (token, expiresAt) = service.CreateToken(
            userId, "test@ticketflow.lk", "Test User", new[] { Roles.Attendee, Roles.Organizer });

        // Assert: decode the token (no signature check needed to read it)
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);

        jwt.Issuer.Should().Be("TicketFlow");
        jwt.Audiences.Should().ContainSingle().Which.Should().Be("TicketFlow.Client");

        jwt.Claims.Should().Contain(c => c.Type == JwtRegisteredClaimNames.Sub && c.Value == userId.ToString());
        jwt.Claims.Should().Contain(c => c.Type == JwtRegisteredClaimNames.Email && c.Value == "test@ticketflow.lk");
        jwt.Claims.Should().Contain(c => c.Type == JwtRegisteredClaimNames.Name && c.Value == "Test User");
        jwt.Claims.Should().Contain(c => c.Type == JwtRegisteredClaimNames.Jti);

        jwt.Claims.Where(c => c.Type == JwtTokenService.RoleClaimType).Select(c => c.Value)
            .Should().BeEquivalentTo(new[] { Roles.Attendee, Roles.Organizer });

        expiresAt.Should().BeCloseTo(DateTime.UtcNow.AddMinutes(60), TimeSpan.FromMinutes(1));
    }
}
