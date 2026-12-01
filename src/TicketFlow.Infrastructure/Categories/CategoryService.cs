using Microsoft.EntityFrameworkCore;
using TicketFlow.Application.Categories;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.Categories;

/// <summary>Reads categories from the database.</summary>
public sealed class CategoryService : ICategoryService
{
    private readonly AppDbContext _db;

    public CategoryService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<CategoryDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        // AsNoTracking: we only read, so EF doesn't need to track changes (faster).
        // Select(...) projects straight into the DTO, so only Id and Name are queried.
        return await _db.Categories
            .AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new CategoryDto(c.Id, c.Name))
            .ToListAsync(cancellationToken);
    }
}
