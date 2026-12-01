namespace TicketFlow.Application.Common;

/// <summary>
/// Recognises image files by their first bytes ("magic numbers") instead of
/// trusting the file name or the Content-Type header, which the uploader controls.
/// A text file renamed to "photo.png" still starts with text, so it's rejected.
/// </summary>
public static class ImageSignature
{
    /// <summary>How many bytes we need to read to recognise every supported format.</summary>
    public const int HeaderLength = 12;

    /// <summary>File extensions we accept in the uploaded file name.</summary>
    public static readonly IReadOnlySet<string> AllowedExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };

    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    private static readonly byte[] Jpeg = { 0xFF, 0xD8, 0xFF };
    private static readonly byte[] Riff = "RIFF"u8.ToArray();
    private static readonly byte[] Webp = "WEBP"u8.ToArray();

    /// <summary>
    /// Returns the real extension (".png", ".jpg" or ".webp") for the given file
    /// header, or null if it is not one of the supported image types.
    /// </summary>
    public static string? DetectExtension(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith(Png))
        {
            return ".png";
        }

        if (header.StartsWith(Jpeg))
        {
            return ".jpg";
        }

        // WebP: "RIFF" + 4 bytes of file size + "WEBP"
        if (header.Length >= 12 && header[..4].SequenceEqual(Riff) && header.Slice(8, 4).SequenceEqual(Webp))
        {
            return ".webp";
        }

        return null;
    }
}
