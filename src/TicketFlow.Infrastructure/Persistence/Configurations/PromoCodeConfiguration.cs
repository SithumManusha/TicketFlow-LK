using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Domain.Entities;

namespace TicketFlow.Infrastructure.Persistence.Configurations;

/// <summary>Maps PromoCode to the "promo_codes" table.</summary>
public class PromoCodeConfiguration : IEntityTypeConfiguration<PromoCode>
{
    /// <summary>Unique index name; PromoCodeService recognises it to answer "code already exists".</summary>
    public const string CodePerEventIndex = "ux_promo_codes_event_code";

    public void Configure(EntityTypeBuilder<PromoCode> builder)
    {
        builder.ToTable("promo_codes", table =>
        {
            // Database safety net mirroring the domain rules.
            table.HasCheckConstraint("ck_promo_codes_one_discount",
                "(\"PercentOff\" IS NULL) <> (\"AmountOffLkr\" IS NULL)");
            table.HasCheckConstraint("ck_promo_codes_percent", "\"PercentOff\" IS NULL OR \"PercentOff\" BETWEEN 1 AND 100");
            table.HasCheckConstraint("ck_promo_codes_used", "\"UsedCount\" >= 0");
        });

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Code).IsRequired().HasMaxLength(PromoCode.MaxCodeLength);
        builder.Property(p => p.AmountOffLkr).HasPrecision(10, 2);
        builder.Ignore(p => p.IsUsedUp);

        // Codes are stored upper-case, so a plain unique index makes them
        // case-insensitively unique per event.
        builder.HasIndex(p => new { p.EventId, p.Code }).IsUnique().HasDatabaseName(CodePerEventIndex);

        builder.HasOne<Event>().WithMany().HasForeignKey(p => p.EventId).OnDelete(DeleteBehavior.Cascade);

        // xmin row version: two buyers using the last use at once -> one retries (see PromoCode).
        builder.Property(p => p.Version).IsRowVersion();
    }
}
