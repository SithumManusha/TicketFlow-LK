using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Infrastructure.Identity;

namespace TicketFlow.Infrastructure.Persistence.Configurations;

/// <summary>
/// Extra column rules for our custom user fields. Identity already configures
/// the standard columns (Email, PasswordHash, ...) in the AspNetUsers table.
/// </summary>
public class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        // FullName is NOT NULL, varchar(150).
        builder.Property(u => u.FullName)
            .IsRequired()
            .HasMaxLength(150);

        // CreatedAt is NOT NULL (stored as "timestamp with time zone" in PostgreSQL).
        builder.Property(u => u.CreatedAt)
            .IsRequired();
    }
}
