using FluentAssertions;
using TicketFlow.Infrastructure.Identity;

namespace TicketFlow.UnitTests.Identity;

/// <summary>
/// Tests for the refresh token helpers: tokens are random, hashes are
/// deterministic, and the stored hash never equals the raw token.
/// </summary>
public class RefreshTokenHasherTests
{
    [Fact]
    public void Hash_SameInput_GivesSameHash()
    {
        var raw = RefreshTokenHasher.Generate();

        RefreshTokenHasher.Hash(raw).Should().Be(RefreshTokenHasher.Hash(raw));
    }

    [Fact]
    public void Hash_IsNotTheRawToken_AndIs64LowercaseHexChars()
    {
        var raw = RefreshTokenHasher.Generate();

        var hash = RefreshTokenHasher.Hash(raw);

        hash.Should().NotBe(raw);
        hash.Should().MatchRegex("^[0-9a-f]{64}$");
    }

    [Fact]
    public void Hash_DifferentInputs_GiveDifferentHashes()
    {
        RefreshTokenHasher.Hash("token-a").Should().NotBe(RefreshTokenHasher.Hash("token-b"));
    }

    [Fact]
    public void Generate_ReturnsUrlSafeRandomTokens()
    {
        var first = RefreshTokenHasher.Generate();
        var second = RefreshTokenHasher.Generate();

        first.Should().NotBe(second);
        first.Should().MatchRegex("^[A-Za-z0-9_-]+$"); // Base64Url alphabet, no padding
        first.Length.Should().Be(86);                   // 64 bytes -> 86 Base64Url characters
    }
}
