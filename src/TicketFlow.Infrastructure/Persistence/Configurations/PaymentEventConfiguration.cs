using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Infrastructure.Payments;

namespace TicketFlow.Infrastructure.Persistence.Configurations;

/// <summary>Maps PaymentEvent to "payment_events".</summary>
public class PaymentEventConfiguration : IEntityTypeConfiguration<PaymentEvent>
{
    public void Configure(EntityTypeBuilder<PaymentEvent> builder)
    {
        builder.ToTable("payment_events");

        // The Stripe event id IS the primary key: inserting the same event twice fails
        // with a unique violation (PostgreSQL error 23505), which we treat as "already done".
        builder.HasKey(e => e.StripeEventId);
        builder.Property(e => e.StripeEventId).HasMaxLength(255).ValueGeneratedNever();
        builder.Property(e => e.Type).IsRequired().HasMaxLength(100);
    }
}
