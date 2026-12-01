using QRCoder;
using TicketFlow.Application.Abstractions;

namespace TicketFlow.Infrastructure.Tickets;

/// <summary>Draws QR codes as PNG images using the QRCoder library (no System.Drawing needed).</summary>
public sealed class QrCoderPngRenderer : IQrCodeRenderer
{
    public byte[] RenderPng(string payload)
    {
        using var generator = new QRCodeGenerator();

        // Error correction level Q: up to ~25% of the code can be damaged (scratched
        // phone screen, glare) and it still scans.
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.Q);

        // 10 pixels per QR "module" gives a crisp image that's still small.
        return new PngByteQRCode(data).GetGraphic(10);
    }
}
