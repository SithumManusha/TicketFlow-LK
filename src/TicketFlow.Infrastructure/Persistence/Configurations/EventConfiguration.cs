using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Domain.Entities;
using TicketFlow.Infrastructure.Identity;

namespace TicketFlow.Infrastructure.Persistence.Configurations;

/// <summary>Maps Event to the "events" table.</summary>
public class EventConfiguration : IEntityTypeConfiguration<Event>
{
    public void Configure(EntityTypeBuilder<Event> builder)
    {
        builder.ToTable("events");
        builder.HasKey(e => e.Id);

        // We create Ids in C# (Guid.NewGuid()), not in the database.
        builder.Property(e => e.Id).ValueGeneratedNever();

        builder.Property(e => e.Title).IsRequired().HasMaxLength(150);
        builder.Property(e => e.Description).IsRequired().HasMaxLength(4000);
        builder.Property(e => e.City).IsRequired().HasMaxLength(80);
        builder.Property(e => e.Venue).IsRequired().HasMaxLength(150);
        builder.Property(e => e.ImageUrl).HasMaxLength(500);
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);

        // Indexes for the public search (Day 6): "published events starting after X",
        // "events in Colombo", "events in category Y".
        builder.HasIndex(e => new { e.Status, e.StartsAt });
        builder.HasIndex(e => e.City);
        builder.HasIndex(e => e.CategoryId);

        // Foreign keys. Restrict = you can't delete a category/user that still has events.
        builder.HasOne<Category>()
            .WithMany()
            .HasForeignKey(e => e.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.OrganizerId)
            .OnDelete(DeleteBehavior.Restrict);

        // An event owns its ticket types. EF fills the private "_ticketTypes" list
        // directly (Field access), because the public TicketTypes property is read-only.
        builder.HasMany(e => e.TicketTypes)
            .WithOne()
            .HasForeignKey(t => t.EventId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(e => e.TicketTypes).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
