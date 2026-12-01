using System.Text;
using FluentAssertions;
using TicketFlow.Application.Common;

namespace TicketFlow.UnitTests.Common;

/// <summary>
/// The upload check must look at the file's bytes, not its name.
/// </summary>
public class ImageSignatureTests
{
    [Fact]
    public void Png_IsRecognised()
    {
        byte[] png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D };

        ImageSignature.DetectExtension(png).Should().Be(".png");
    }

    [Fact]
    public void Jpeg_IsRecognised()
    {
        byte[] jpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01 };

        ImageSignature.DetectExtension(jpeg).Should().Be(".jpg");
    }

    [Fact]
    public void Webp_IsRecognised()
    {
        var webp = Encoding.ASCII.GetBytes("RIFF").Concat(new byte[] { 0x24, 0x00, 0x00, 0x00 })
            .Concat(Encoding.ASCII.GetBytes("WEBP")).ToArray();

        ImageSignature.DetectExtension(webp).Should().Be(".webp");
    }

    [Fact]
    public void TextFileRenamedToPng_IsRejected()
    {
        // Imagine "notes.txt" renamed to "photo.png": the name says PNG, the bytes say text.
        var text = Encoding.UTF8.GetBytes("hello, this is not an image");

        ImageSignature.DetectExtension(text).Should().BeNull();
    }

    [Fact]
    public void RiffButNotWebp_IsRejected()
    {
        // A WAV audio file also starts with "RIFF" but has "WAVE" at offset 8.
        var wav = Encoding.ASCII.GetBytes("RIFF").Concat(new byte[4]).Concat(Encoding.ASCII.GetBytes("WAVE")).ToArray();

        ImageSignature.DetectExtension(wav).Should().BeNull();
    }

    [Fact]
    public void TooShort_IsRejected()
    {
        ImageSignature.DetectExtension(new byte[] { 0x89, 0x50 }).Should().BeNull();
    }

    [Theory]
    [InlineData(".png", true)]
    [InlineData(".JPG", true)]
    [InlineData(".jpeg", true)]
    [InlineData(".webp", true)]
    [InlineData(".gif", false)]
    [InlineData(".exe", false)]
    public void AllowedExtensions(string extension, bool allowed)
    {
        ImageSignature.AllowedExtensions.Contains(extension).Should().Be(allowed);
    }
}
