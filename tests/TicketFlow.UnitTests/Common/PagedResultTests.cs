using FluentAssertions;
using TicketFlow.Application.Common;

namespace TicketFlow.UnitTests.Common;

/// <summary>Checks the paging maths (TotalPages, next/previous flags).</summary>
public class PagedResultTests
{
    [Theory]
    [InlineData(0, 12, 0)]   // nothing found -> no pages
    [InlineData(1, 12, 1)]
    [InlineData(12, 12, 1)]  // exactly one full page
    [InlineData(13, 12, 2)]  // one extra item needs a second page
    [InlineData(30, 12, 3)]
    [InlineData(100, 50, 2)]
    public void TotalPages_RoundsUp(int totalCount, int pageSize, int expectedPages)
    {
        var result = new PagedResult<int>(Array.Empty<int>(), 1, pageSize, totalCount);

        result.TotalPages.Should().Be(expectedPages);
    }

    [Fact]
    public void FirstOfThreePages_HasNextButNoPrevious()
    {
        var result = new PagedResult<int>(new[] { 1, 2 }, 1, 12, 30);

        result.HasPreviousPage.Should().BeFalse();
        result.HasNextPage.Should().BeTrue();
    }

    [Fact]
    public void LastPage_HasPreviousButNoNext()
    {
        var result = new PagedResult<int>(new[] { 1 }, 3, 12, 30);

        result.HasPreviousPage.Should().BeTrue();
        result.HasNextPage.Should().BeFalse();
    }
}
