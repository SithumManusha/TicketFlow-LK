using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Domain.Entities;
using TicketFlow.Infrastructure.Identity;

namespace TicketFlow.Infrastructure.Persistence.Configurations;

/// <summary>Maps WaitlistEntry to the "waitlist_entries" table.</summary>
public class WaitlistEntryConfiguration : IEntityTypeConfiguration<WaitlistEntry>
{
    /// <summary>Partial unique index name; WaitlistService recognises it to answer "already in line".</summary>
    public const string OneActivePerUserIndex = "ux_waitlist_one_active_per_user";

    public void Configure(EntityTypeBuilder<WaitlistEntry> builder)
    {
        builder.ToTable("waitlist_entries", table =>
            table.HasCheckConstraint("ck_waitlist_quantity", $"\"Quantity\" BETWEEN 1 AND {WaitlistEntry.MaxQuantity}"));

        builder.HasKey(w => w.Id);
        builder.Property(w => w.Id).ValueGeneratedNever();
        builder.Property(w => w.Status).HasConversion<string>().HasMaxLength(20);
        builder.Ignore(w => w.IsActive);

        // One ACTIVE place in line per person per ticket type, enforced by PostgreSQL
        // (a "partial" unique index: only rows that are Waiting or Offered count).
        // Old Expired/Cancelled/Accepted rows don't block joining again later.
        builder.HasIndex(w => new { w.TicketTypeId, w.UserId })
            .IsUnique()
            .HasFilter("\"Status\" IN ('Waiting', 'Offered')")
            .HasDatabaseName(OneActivePerUserIndex);

        // The queue itself: "waiting entries of this ticket type, oldest first".
        builder.HasIndex(w => new { w.TicketTypeId, w.Status, w.CreatedAt });

        builder.HasOne<Event>().WithMany().HasForeignKey(w => w.EventId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<TicketType>().WithMany().HasForeignKey(w => w.TicketTypeId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(w => w.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Order>().WithMany().HasForeignKey(w => w.OfferOrderId).OnDelete(DeleteBehavior.SetNull);

        // xmin row version: stops two job runs offering the same entry twice.
        builder.Property(w => w.Version).IsRowVersion();
    }
}
