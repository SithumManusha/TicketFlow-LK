using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Domain.Entities;

namespace TicketFlow.Infrastructure.Persistence.Configurations;

/// <summary>Maps TicketType to the "ticket_types" table.</summary>
public class TicketTypeConfiguration : IEntityTypeConfiguration<TicketType>
{
    public void Configure(EntityTypeBuilder<TicketType> builder)
    {
        builder.ToTable("ticket_types", table =>
        {
            // A last line of defence in the database itself: counts can never go
            // negative and we can never sell/hold more seats than exist.
            table.HasCheckConstraint("ck_ticket_types_counts",
                "\"Sold\" >= 0 AND \"Held\" >= 0 AND \"Sold\" + \"Held\" <= \"Capacity\"");
        });

        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever(); // Id is created in C#

        builder.Property(t => t.Name).IsRequired().HasMaxLength(100);

        // Money: exact decimal with 2 decimal places (never use float/double for money).
        builder.Property(t => t.PriceLkr).HasPrecision(10, 2);

        // Not stored: it's calculated from Capacity - Sold - Held.
        builder.Ignore(t => t.Available);

        // One "VIP" per event (the domain also checks this, case-insensitively).
        builder.HasIndex(t => new { t.EventId, t.Name }).IsUnique();

        // OPTIMISTIC CONCURRENCY (prepares Day 9 overselling protection):
        // PostgreSQL gives every row a hidden system column "xmin" that changes
        // whenever the row is updated. Npgsql maps a uint property marked as
        // IsRowVersion() to that column. EF Core then adds "WHERE xmin = <value I read>"
        // to every UPDATE. If two buyers read the same row and both try to update
        // Sold/Held, the second UPDATE matches 0 rows and EF throws
        // DbUpdateConcurrencyException instead of silently overselling.
        builder.Property(t => t.Version).IsRowVersion();
    }
}
