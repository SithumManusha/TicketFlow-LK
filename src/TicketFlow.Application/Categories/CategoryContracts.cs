namespace TicketFlow.Application.Categories;

/// <summary>A category as returned by the API: just its id and name.</summary>
public sealed record CategoryDto(int Id, string Name);

/// <summary>
/// Read-only category queries. The interface lives in Application; the EF Core
/// implementation lives in Infrastructure (same pattern as IAuthService).
/// </summary>
public interface ICategoryService
{
    /// <summary>All categories, ordered by name.</summary>
    Task<IReadOnlyList<CategoryDto>> GetAllAsync(CancellationToken cancellationToken = default);
}
