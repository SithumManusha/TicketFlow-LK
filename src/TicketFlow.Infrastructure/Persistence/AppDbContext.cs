using Microsoft.EntityFrameworkCore;
using TicketFlow.Domain.Entities;

namespace TicketFlow.Infrastructure.Persistence;

/// <summary>
/// The EF Core "unit of work": it represents a session with the database.
/// Each DbSet below becomes a table you can query with LINQ.
/// </summary>
public class AppDbContext : DbContext
{
    // The options (which database, connection string) are passed in by dependency injection.
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    /// <summary>The "categories" table.</summary>
    public DbSet<Category> Categories => Set<Category>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Finds every IEntityTypeConfiguration<T> class in this project
        // (e.g. CategoryConfiguration) and applies it. This keeps table
        // rules in small separate files instead of one huge method.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
