using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Domain.Entities;

namespace TicketFlow.Infrastructure.Persistence.Configurations;

/// <summary>
/// Tells EF Core how the Category entity maps to the database table.
/// Picked up automatically by ApplyConfigurationsFromAssembly in AppDbContext.
/// </summary>
public class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        // Table name in PostgreSQL.
        builder.ToTable("categories");

        // Primary key.
        builder.HasKey(c => c.Id);

        // Name is NOT NULL and at most 100 characters (varchar(100)).
        builder.Property(c => c.Name)
            .IsRequired()
            .HasMaxLength(100);

        // No two categories may share the same name.
        builder.HasIndex(c => c.Name).IsUnique();

        // Seed data: these rows are inserted by the migration.
        // Seeded rows need explicit Ids so EF can track them between migrations.
        builder.HasData(
            new Category { Id = 1, Name = "Music" },
            new Category { Id = 2, Name = "Theatre" },
            new Category { Id = 3, Name = "Sports" },
            new Category { Id = 4, Name = "Workshop" },
            new Category { Id = 5, Name = "Campus" });
    }
}
