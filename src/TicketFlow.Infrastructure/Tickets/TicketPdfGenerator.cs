using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace TicketFlow.Infrastructure.Tickets;

/// <summary>Everything printed on one ticket page.</summary>
public sealed record TicketPdfModel(
    Guid TicketId, string EventTitle, DateTime StartsAtUtc, string Venue, string City,
    string TicketTypeName, string HolderName, Guid OrderId, byte[] QrPng);

/// <summary>
/// Builds the tickets PDF (one page per ticket, with its QR code) using QuestPDF.
/// QuestPDF describes a document in C# (pages, rows, columns, text, images) and
/// renders it to PDF bytes, so no HTML-to-PDF browser is needed.
/// </summary>
public sealed class TicketPdfGenerator
{
    private static readonly TimeZoneInfo SriLanka = FindSriLankaTimeZone();

    /// <summary>
    /// Fonts tried in order for every character. QuestPDF's built-in Latin font (Lato)
    /// has no Sinhala or Tamil letters, so names like "நிமல் பெரேரா" need fallbacks.
    /// We register them from the font files that exist on this machine:
    ///  - Linux/Docker: Noto Sans Sinhala + Noto Sans Tamil (apt package fonts-noto-core)
    ///  - Windows: Nirmala UI (ships with Windows, covers both scripts)
    /// Only fonts that were really found are listed (QuestPDF rejects unknown names).
    /// </summary>
    private static readonly string[] FontFallbacks;

    private static readonly (string Family, string[] Paths)[] OptionalFonts =
    {
        ("Noto Sans Sinhala", new[] { "/usr/share/fonts/truetype/noto/NotoSansSinhala-Regular.ttf" }),
        ("Noto Sans Tamil", new[] { "/usr/share/fonts/truetype/noto/NotoSansTamil-Regular.ttf" }),
        ("Nirmala UI", new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "Nirmala.ttc") }),
    };

    static TicketPdfGenerator()
    {
        // QuestPDF is free for individuals, students and small companies under its
        // Community license; we must say which license we use before generating.
        QuestPDF.Settings.License = LicenseType.Community;

        // If a character exists in none of the fonts (e.g. an emoji), draw a placeholder
        // box instead of throwing: a missing glyph must never stop a buyer's tickets email.
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;

        var families = new List<string> { "Lato" };
        foreach (var (family, paths) in OptionalFonts)
        {
            var path = paths.FirstOrDefault(File.Exists);
            if (path is null)
            {
                continue;
            }

            // The family name is read from the file itself (it's the one listed above).
            QuestPDF.Drawing.FontManager.RegisterFontFromFile(path);
            families.Add(family);
        }

        FontFallbacks = families.ToArray();
    }

    /// <summary>True if fonts for Sinhala and Tamil were found on this machine.</summary>
    public static bool HasSinhalaAndTamilFonts =>
        FontFallbacks.Contains("Nirmala UI") ||
        (FontFallbacks.Contains("Noto Sans Sinhala") && FontFallbacks.Contains("Noto Sans Tamil"));

    public byte[] Generate(IReadOnlyList<TicketPdfModel> tickets)
    {
        return Document.Create(container =>
        {
            foreach (var ticket in tickets)
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A5.Landscape());
                    page.Margin(28);
                    page.DefaultTextStyle(x => x.FontFamily(FontFallbacks).FontSize(11).FontColor(Colors.Grey.Darken3));

                    page.Header().Row(row =>
                    {
                        row.RelativeItem().Text(text =>
                        {
                            text.Span("TicketFlow").FontSize(16).Bold().FontColor(Colors.Indigo.Darken1);
                            text.Span("LK").FontSize(16).Bold().FontColor(Colors.Amber.Darken1);
                        });
                        row.AutoItem().AlignRight().Text("E-TICKET").FontSize(10).SemiBold().FontColor(Colors.Grey.Medium);
                    });

                    page.Content().PaddingVertical(12).Row(row =>
                    {
                        row.RelativeItem().PaddingRight(16).Column(col =>
                        {
                            col.Spacing(6);
                            col.Item().Text(ticket.EventTitle).FontSize(20).Bold().FontColor(Colors.Black);
                            col.Item().Text(ToSriLankaTime(ticket.StartsAtUtc).ToString("dddd, d MMMM yyyy, h:mm tt") + " (Sri Lanka time)");
                            col.Item().Text($"{ticket.Venue}, {ticket.City}");
                            col.Item().PaddingTop(10).Text(text =>
                            {
                                text.Span("Ticket: ").SemiBold();
                                text.Span(ticket.TicketTypeName);
                            });
                            col.Item().Text(text =>
                            {
                                text.Span("Holder: ").SemiBold();
                                text.Span(ticket.HolderName);
                            });
                            col.Item().PaddingTop(10).Text($"Ticket #{ticket.TicketId:N}").FontSize(8).FontColor(Colors.Grey.Medium);
                            col.Item().Text($"Order #{ticket.OrderId:N}").FontSize(8).FontColor(Colors.Grey.Medium);
                        });

                        row.ConstantItem(170).AlignMiddle().Image(ticket.QrPng);
                    });

                    page.Footer().Text("Show this QR code at the entrance. Each code can be scanned once. Do not share it.")
                        .FontSize(8).FontColor(Colors.Grey.Medium);
                });
            }
        }).GeneratePdf();
    }

    private static DateTime ToSriLankaTime(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), SriLanka);

    private static TimeZoneInfo FindSriLankaTimeZone()
    {
        // "Asia/Colombo" on Linux/macOS, "Sri Lanka Standard Time" on Windows (.NET 8 maps both).
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Asia/Colombo");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.CreateCustomTimeZone("Sri Lanka", TimeSpan.FromHours(5.5), "Sri Lanka", "Sri Lanka");
        }
    }
}
