using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.Extensions.Options;
using TicketFlow.Infrastructure.Tickets;

namespace TicketFlow.UnitTests.Tickets;

/// <summary>
/// The QR signature must accept exactly what we signed and reject everything else.
/// </summary>
public class HmacQrSignerTests
{
    private static HmacQrSigner NewSigner(byte[]? key = null) =>
        new(Options.Create(new QrOptions { SigningKey = Convert.ToBase64String(key ?? RandomNumberGenerator.GetBytes(32)) }));

    [Fact]
    public void SignThenVerify_RoundTrips()
    {
        var signer = NewSigner();
        var ticketId = Guid.NewGuid();

        var payload = signer.Sign(ticketId);

        payload.Should().StartWith($"TF1.{ticketId:N}.");
        signer.TryVerify(payload, out var verifiedId).Should().BeTrue();
        verifiedId.Should().Be(ticketId);
    }

    [Fact]
    public void Sign_IsDeterministic_ForSameKeyAndId()
    {
        var signer = NewSigner();
        var id = Guid.NewGuid();

        signer.Sign(id).Should().Be(signer.Sign(id));
    }

    [Fact]
    public void TamperedTicketId_IsRejected()
    {
        var signer = NewSigner();
        var payload = signer.Sign(Guid.NewGuid());
        var parts = payload.Split('.');

        // Keep the signature but put a different ticket id in front of it.
        var forged = $"{parts[0]}.{Guid.NewGuid():N}.{parts[2]}";

        signer.TryVerify(forged, out var id).Should().BeFalse();
        id.Should().Be(Guid.Empty);
    }

    [Fact]
    public void TamperedSignature_IsRejected()
    {
        var signer = NewSigner();
        var payload = signer.Sign(Guid.NewGuid());

        // Change one character of the signature part.
        var last = payload[^1];
        var tampered = payload[..^1] + (last == 'A' ? 'B' : 'A');

        signer.TryVerify(tampered, out _).Should().BeFalse();
    }

    [Fact]
    public void TamperedFirstSignatureCharacter_IsRejected()
    {
        var signer = NewSigner();
        var payload = signer.Sign(Guid.NewGuid());
        var signatureStart = payload.LastIndexOf('.') + 1;
        var c = payload[signatureStart];
        var tampered = payload[..signatureStart] + (c == 'A' ? 'B' : 'A') + payload[(signatureStart + 1)..];

        signer.TryVerify(tampered, out _).Should().BeFalse();
    }

    [Fact]
    public void SignatureFromAnotherKey_IsRejected()
    {
        var ours = NewSigner();
        var attackers = NewSigner(); // different random key

        var payload = attackers.Sign(Guid.NewGuid());

        ours.TryVerify(payload, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("TF1.not-a-guid.abc")]
    [InlineData("TF2.00000000000000000000000000000000.AAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("TF1.00000000000000000000000000000000.!!!not-base64!!!")]
    [InlineData("TF1.00000000000000000000000000000000.AAAA")] // too short
    [InlineData("TF1.00000000000000000000000000000000.AAAAAAAAAAAAAAAAAAAAAA.extra")]
    public void Garbage_IsRejected(string? payload)
    {
        NewSigner().TryVerify(payload, out var id).Should().BeFalse();
        id.Should().Be(Guid.Empty);
    }

    [Fact]
    public void KeyShorterThan32Bytes_IsRefused()
    {
        var act = () => NewSigner(RandomNumberGenerator.GetBytes(16));

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void MissingKey_SignThrowsClearError()
    {
        var signer = new HmacQrSigner(Options.Create(new QrOptions()));

        var act = () => signer.Sign(Guid.NewGuid());

        act.Should().Throw<InvalidOperationException>().WithMessage("*Qr:SigningKey*");
    }
}
