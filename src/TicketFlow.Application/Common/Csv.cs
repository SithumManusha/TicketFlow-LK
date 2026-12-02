using System.Text;

namespace TicketFlow.Application.Common;

/// <summary>
/// Tiny CSV helpers (RFC 4180 style) with protection against "CSV injection".
///
/// CSV INJECTION: when a spreadsheet opens a CSV, a cell that starts with = + - @
/// (or a tab / carriage return) can be treated as a FORMULA. A buyer could register
/// with the name  =HYPERLINK("http://evil...")  and the organizer's Excel would run it.
/// We neutralise such cells by putting a single quote in front, so Excel shows
/// the text instead of executing it.
/// </summary>
public static class Csv
{
    private static readonly char[] FormulaStarters = { '=', '+', '-', '@', '\t', '\r' };
    private static readonly char[] NeedsQuoting = { ',', '"', '\n', '\r' };

    /// <summary>One cell, made safe and quoted if needed.</summary>
    public static string Cell(string? value)
    {
        value ??= string.Empty;

        if (value.Length > 0 && Array.IndexOf(FormulaStarters, value[0]) >= 0)
        {
            value = "'" + value;
        }

        // Cells containing commas, quotes or line breaks go inside "..." and inner quotes are doubled.
        if (value.IndexOfAny(NeedsQuoting) >= 0)
        {
            value = "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        return value;
    }

    /// <summary>A whole line: cells joined by commas, ending with CRLF (what Excel expects).</summary>
    public static string Row(params string?[] cells) => string.Join(",", cells.Select(Cell)) + "\r\n";

    /// <summary>
    /// A file-name-friendly version of a title: "Colombo Jazz Festival 2026!" -> "colombo-jazz-festival-2026".
    /// </summary>
    public static string Slug(string text, int maxLength = 60)
    {
        var builder = new StringBuilder();
        var lastWasDash = false;
        foreach (var c in text.ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                builder.Append(c);
                lastWasDash = false;
            }
            else if (!lastWasDash && builder.Length > 0)
            {
                builder.Append('-');
                lastWasDash = true;
            }
        }

        var slug = builder.ToString().Trim('-');
        if (slug.Length > maxLength)
        {
            slug = slug[..maxLength].TrimEnd('-');
        }

        return slug.Length == 0 ? "event" : slug;
    }
}
