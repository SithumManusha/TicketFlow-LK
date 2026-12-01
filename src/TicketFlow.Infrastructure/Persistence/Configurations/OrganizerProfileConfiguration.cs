using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Domain.Entities;
using TicketFlow.Infrastructure.Identity;

namespace TicketFlow.Infrastructure.Persistence.Configurations;

/// <summary>Maps OrganizerProfile to the "organizer_profiles" table.</summary>
public class OrganizerProfileConfiguration : IEntityTypeConfiguration<OrganizerProfile>
{
    public void Configure(EntityTypeBuilder<OrganizerProfile> builder)
    {
        builder.ToTable("organizer_profiles");

        // UserId is both the primary key and the foreign key: one application per user.
        builder.HasKey(p => p.UserId);
        builder.HasOne<ApplicationUser>()
            .WithOne()
            .HasForeignKey<OrganizerProfile>(p => p.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(p => p.OrgName).IsRequired().HasMaxLength(200);
        builder.Property(p => p.Phone).IsRequired().HasMaxLength(30);
        builder.Property(p => p.RejectionReason).HasMaxLength(500);

        // Store the enum as readable text ("Pending") instead of a number.
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);

        // Admins filter by status, so index it.
        builder.HasIndex(p => p.Status);
    }
}
