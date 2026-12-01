namespace TicketFlow.Application.Common;

/// <summary>
/// One page of a bigger list, plus the numbers a UI needs to draw a pager.
/// Example: 30 events, PageSize 12 -> TotalPages 3; page 3 has 6 items.
/// </summary>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    /// <summary>How many pages exist in total (0 when there are no items).</summary>
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);

    public bool HasPreviousPage => Page > 1;

    public bool HasNextPage => Page < TotalPages;
}
