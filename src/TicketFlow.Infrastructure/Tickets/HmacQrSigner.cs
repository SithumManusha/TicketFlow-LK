using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using TicketFlow.Application.Abstractions;

namespace TicketFlow.Infrastructure.Tickets;

/// <summary>Settings bound from the "Qr" section. SigningKey is a SECRET (user-secrets / env var).</summary>
public sealed class QrOptions
{
    public const string SectionName = "Qr";

    /// <summary>Base64 of at least 32 random bytes. Changing it invalidates every QR code already issued.</summary>
    public string SigningKey { get; set; } = string.Empty;
}

/// <summary>
/// Signs QR payloads with HMAC-SHA256.
///
/// WHAT IS AN HMAC? A "keyed hash": HMAC(key, message) gives a fingerprint of the
/// message that can only be computed by someone who knows the key. Change one
/// character of the message (or use another key) and the fingerprint is completely
/// different. So if the fingerprint in a QR code matches what WE compute, the
/// ticket id inside it was written by us and not edited.
///
/// Payload format: "TF1.{ticketId without dashes}.{base64url of the first 16 bytes of the HMAC}"
///   - "TF1" = TicketFlow format version 1 (lets us change the format later).
///   - 16 bytes (128 bits) is plenty to make guessing impossible and keeps the QR small.
///   - The version prefix is part of the signed text, so it can't be swapped either.
///
/// This is NOT encryption: the ticket id is readable. That's fine, the id alone is
/// useless without a matching signature.
/// </summary>
public sealed class HmacQrSigner : IQrSigner
{
    private const string Version = "TF1";
    private const int SignatureBytes = 16;

    private readonly byte[]? _key;

    public HmacQrSigner(IOptions<QrOptions> options)
    {
        var configured = options.Value.SigningKey;
        if (!string.IsNullOrWhiteSpace(configured))
        {
            _key = Convert.FromBase64String(configured);
            if (_key.Length < 32)
            {
                throw new InvalidOperationException("Qr:SigningKey must be at least 32 bytes (base64).");
            }
        }
    }

    public string Sign(Guid ticketId)
    {
        var id = ticketId.ToString("N"); // 32 hex characters, no dashes
        var signature = ComputeSignature(id);
        return $"{Version}.{id}.{WebEncoders.Base64UrlEncode(signature)}";
    }

    public bool TryVerify(string? payload, out Guid ticketId)
    {
        ticketId = Guid.Empty;
        if (string.IsNullOrWhiteSpace(payload))
        {
            return false;
        }

        // Expect exactly three parts: version, id, signature.
        var parts = payload.Split('.');
        if (parts.Length != 3 || parts[0] != Version || !Guid.TryParseExact(parts[1], "N", out var parsedId))
        {
            return false;
        }

        byte[] presented;
        try
        {
            presented = WebEncoders.Base64UrlDecode(parts[2]);
        }
        catch (FormatException)
        {
            return false;
        }

        if (presented.Length != SignatureBytes)
        {
            return false;
        }

        // Only accept the ONE canonical spelling. 16 bytes take 22 base64 characters
        // and the last character has 4 unused bits, so e.g. "...A" and "...B" can decode
        // to the same bytes. Re-encoding and comparing makes every valid QR string unique.
        if (WebEncoders.Base64UrlEncode(presented) != parts[2])
        {
            return false;
        }

        var expected = ComputeSignature(parts[1]);

        // FixedTimeEquals takes the same time whether the first byte or the last byte
        // differs. A normal "==" stops at the first difference, and an attacker could
        // measure those tiny time differences to guess a valid signature byte by byte.
        if (!CryptographicOperations.FixedTimeEquals(presented, expected))
        {
            return false;
        }

        ticketId = parsedId;
        return true;
    }

    private byte[] ComputeSignature(string idWithoutDashes)
    {
        var key = _key ?? throw new InvalidOperationException("Qr:SigningKey is not configured, so tickets can't be signed.");
        var fullHmac = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{Version}.{idWithoutDashes}"));
        return fullHmac[..SignatureBytes]; // first 16 of the 32 bytes
    }
}
