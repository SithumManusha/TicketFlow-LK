using FluentAssertions;
using TicketFlow.Application.Common;
using TicketFlow.Application.Events;

namespace TicketFlow.UnitTests.Common;

/// <summary>CSV escaping + injection guard, file-name slugs, and the sales-per-day series.</summary>
public class CsvAndSalesSeriesTests
{
    // ------------------------------------------------------------------ CSV

    [Theory]
    [InlineData("Nimal Perera", "Nimal Perera")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("Perera, Nimal", "\"Perera, Nimal\"")]          // comma -> quoted
    [InlineData("The \"Boss\"", "\"The \"\"Boss\"\"\"")]       // quotes doubled
    [InlineData("line1\nline2", "\"line1\nline2\"")]            // newline -> quoted
    [InlineData("නිමල් පෙරේරා", "නිමල් පෙරේරා")]                  // Sinhala untouched
    [InlineData("சுரேஷ்", "சுரேஷ்")]                               // Tamil untouched
    public void Cell_EscapesLikeExcelExpects(string? input, string expected)
    {
        Csv.Cell(input).Should().Be(expected);
    }

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+94771234567", "'+94771234567")]
    [InlineData("-2", "'-2")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("\tTAB", "'\tTAB")]
    [InlineData("=HYPERLINK(\"http://evil\",\"x\")", "\"'=HYPERLINK(\"\"http://evil\"\",\"\"x\"\")\"")]
    public void Cell_NeutralisesFormulas(string input, string expected)
    {
        Csv.Cell(input).Should().Be(expected);
    }

    [Fact]
    public void Row_JoinsCellsAndEndsWithCrLf()
    {
        Csv.Row("a", "b,c", null).Should().Be("a,\"b,c\",\r\n");
    }

    [Theory]
    [InlineData("Colombo Jazz Festival 2026!", "colombo-jazz-festival-2026")]
    [InlineData("  AI in Sri Lanka: Developer Meetup  ", "ai-in-sri-lanka-developer-meetup")]
    [InlineData("යාපනය සංගීත උළෙල", "event")] // nothing ASCII left -> safe fallback
    [InlineData("---", "event")]
    public void Slug_IsFileNameSafe(string title, string expected)
    {
        Csv.Slug(title).Should().Be(expected);
    }

    [Fact]
    public void Slug_IsCappedInLength()
    {
        Csv.Slug(new string('a', 100), maxLength: 10).Should().Be("aaaaaaaaaa");
    }

    // ------------------------------------------------------------------ sales per day

    // 2026-12-10 12:00 UTC = 17:30 in Sri Lanka.
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Build_Returns30Days_OldestFirst_WithZeroDays()
    {
        var series = SalesSeries.Build(Array.Empty<(DateTime, int, decimal)>(), Now);

        series.Should().HaveCount(30);
        series[0].Date.Should().Be(new DateOnly(2026, 11, 11));
        series[^1].Date.Should().Be(new DateOnly(2026, 12, 10));
        series.Should().OnlyContain(d => d.Tickets == 0 && d.RevenueLkr == 0);
    }

    [Fact]
    public void Build_SumsPerSriLankaDay()
    {
        var payments = new[]
        {
            (new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc), 2, 5000m),
            (new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc), 1, 2500m),
            // 19:00 UTC on the 9th is 00:30 on the 10th in Sri Lanka -> counts for the 10th.
            (new DateTime(2026, 12, 9, 19, 0, 0, DateTimeKind.Utc), 3, 4500m),
        };

        var series = SalesSeries.Build(payments, Now);

        series.Single(d => d.Date == new DateOnly(2026, 12, 9)).Should().Be(new DailySalesDto(new DateOnly(2026, 12, 9), 3, 7500m));
        series.Single(d => d.Date == new DateOnly(2026, 12, 10)).Should().Be(new DailySalesDto(new DateOnly(2026, 12, 10), 3, 4500m));
        series.Sum(d => d.Tickets).Should().Be(6);
    }

    [Fact]
    public void Build_IgnoresPaymentsOutsideTheWindow()
    {
        var payments = new[]
        {
            (Now.AddDays(-45), 5, 1000m), // too old
            (Now.AddDays(2), 5, 1000m),   // in the future (clock skew)
        };

        SalesSeries.Build(payments, Now).Sum(d => d.Tickets).Should().Be(0);
    }

    [Fact]
    public void RangeStartUtc_IsMidnightSriLankaTime29DaysAgo()
    {
        // First day 2026-11-11 00:00 in Sri Lanka = 2026-11-10 18:30 UTC.
        SalesSeries.RangeStartUtc(Now).Should().Be(new DateTime(2026, 11, 10, 18, 30, 0, DateTimeKind.Utc));
    }
}
