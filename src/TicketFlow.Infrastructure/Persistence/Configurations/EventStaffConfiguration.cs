using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Domain.Entities;
using TicketFlow.Infrastructure.Identity;

namespace TicketFlow.Infrastructure.Persistence.Configurations;

/// <summary>Maps EventStaff to the "event_staff" table.</summary>
public class EventStaffConfiguration : IEntityTypeConfiguration<EventStaff>
{
    public void Configure(EntityTypeBuilder<EventStaff> builder)
    {
        builder.ToTable("event_staff");

        // Composite primary key: the same user can be assigned to an event only once.
        builder.HasKey(s => new { s.EventId, s.UserId });

        builder.HasOne<Event>()
            .WithMany()
            .HasForeignKey(s => s.EventId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // "Which events is this staff member assigned to?" (used on gate-scan day)
        builder.HasIndex(s => s.UserId);
    }
}
