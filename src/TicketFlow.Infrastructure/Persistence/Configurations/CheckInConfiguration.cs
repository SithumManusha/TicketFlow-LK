using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Domain.Entities;
using TicketFlow.Infrastructure.Identity;

namespace TicketFlow.Infrastructure.Persistence.Configurations;

/// <summary>Maps CheckIn to "check_ins".</summary>
public class CheckInConfiguration : IEntityTypeConfiguration<CheckIn>
{
    public void Configure(EntityTypeBuilder<CheckIn> builder)
    {
        builder.ToTable("check_ins");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.DeviceId).HasMaxLength(CheckIn.MaxDeviceIdLength);

        // THE rule of the gate: one check-in per ticket. If two scanners insert at the
        // same moment, PostgreSQL lets the first one in and rejects the second (23505).
        builder.HasIndex(c => c.TicketId).IsUnique();

        // "How many people are in?" per event.
        builder.HasIndex(c => c.EventId);

        builder.HasOne<Ticket>().WithMany().HasForeignKey(c => c.TicketId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Event>().WithMany().HasForeignKey(c => c.EventId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.StaffUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
