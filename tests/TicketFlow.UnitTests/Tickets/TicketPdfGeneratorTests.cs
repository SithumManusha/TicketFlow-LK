using System.Text;
using FluentAssertions;
using TicketFlow.Infrastructure.Tickets;

namespace TicketFlow.UnitTests.Tickets;

/// <summary>
/// The tickets PDF renders (with QR images and Sinhala/Tamil text) on every OS we
/// run on: Windows for development, Linux in Docker and CI.
/// </summary>
public class TicketPdfGeneratorTests
{
    [Fact]
    public void Generate_OnePagePerTicket_IsAValidPdf()
    {
        var qr = new QrCoderPngRenderer().RenderPng("TF1.test");
        var tickets = Enumerable.Range(1, 3).Select(i => new TicketPdfModel(
            Guid.NewGuid(), "Jaffna Music Festival 2027", new DateTime(2027, 2, 6, 11, 30, 0, DateTimeKind.Utc),
            "Duraiappah Stadium", "Jaffna", "General", i == 2 ? "நிமல் பெரேரா" : "Nimal Perera", Guid.NewGuid(), qr)).ToList();

        var pdf = new TicketPdfGenerator().Generate(tickets);

        Encoding.ASCII.GetString(pdf, 0, 5).Should().Be("%PDF-");
        pdf.Length.Should().BeGreaterThan(5_000);

        // Each page is a "/Type /Page" object in the file.
        var text = Encoding.Latin1.GetString(pdf);
        System.Text.RegularExpressions.Regex.Matches(text, @"/Type\s*/Page[^s]").Count.Should().Be(3);
    }

    [Fact]
    public void SinhalaAndTamilNames_RenderWithRealGlyphs_WhenFontsAreInstalled()
    {
        var generator = new TicketPdfGenerator(); // runs the font registration
        if (!TicketPdfGenerator.HasSinhalaAndTamilFonts)
        {
            return; // e.g. a bare CI runner without the fonts: the other test covers "no crash"
        }

        // Turn the strict check back on for this test: any missing letter would now throw.
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = true;
        try
        {
            var qr = new QrCoderPngRenderer().RenderPng("TF1.test");
            var act = () => generator.Generate(new[]
            {
                new TicketPdfModel(Guid.NewGuid(), "යාපනය සංගීත උළෙල", DateTime.UtcNow, "Venue", "Jaffna", "General", "නිමල් පෙරේරා", Guid.NewGuid(), qr),
                new TicketPdfModel(Guid.NewGuid(), "யாழ் இசை விழா", DateTime.UtcNow, "Venue", "Jaffna", "General", "நிமல் பெரேரா", Guid.NewGuid(), qr),
            });

            act.Should().NotThrow();
        }
        finally
        {
            QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;
        }
    }
}
