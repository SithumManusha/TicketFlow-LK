using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Domain.Entities;
using TicketFlow.Infrastructure.Identity;

namespace TicketFlow.Infrastructure.Persistence.Configurations;

/// <summary>Maps Order to "orders" and OrderItem to "order_items".</summary>
public class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("orders");
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever(); // created in C#

        builder.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(o => o.TotalLkr).HasPrecision(10, 2);
        builder.Property(o => o.StripeSessionId).HasMaxLength(255);
        builder.Property(o => o.CheckoutUrl).HasMaxLength(2048);
        builder.Property(o => o.StripePaymentIntentId).HasMaxLength(255);

        // One Stripe session belongs to exactly one order. (PostgreSQL allows many NULLs
        // in a unique index, so orders without a session are fine.)
        builder.HasIndex(o => o.StripeSessionId).IsUnique();

        // "My orders" and "does this user already have a pending order?"
        builder.HasIndex(o => new { o.UserId, o.Status });
        // The Day 20 job: "find Pending orders whose ExpiresAt has passed".
        builder.HasIndex(o => new { o.Status, o.ExpiresAt });

        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(o => o.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Event>().WithMany().HasForeignKey(o => o.EventId).OnDelete(DeleteBehavior.Restrict);

        // An order owns its items; EF fills the private _items list directly.
        builder.HasMany(o => o.Items).WithOne().HasForeignKey(i => i.OrderId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(o => o.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

/// <summary>Maps OrderItem to "order_items".</summary>
public class OrderItemConfiguration : IEntityTypeConfiguration<OrderItem>
{
    public void Configure(EntityTypeBuilder<OrderItem> builder)
    {
        builder.ToTable("order_items");
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();

        builder.Property(i => i.UnitPriceLkr).HasPrecision(10, 2);
        builder.Ignore(i => i.LineTotalLkr); // calculated in C#

        // Restrict: a ticket type that appears on orders can't be deleted.
        builder.HasOne<TicketType>().WithMany().HasForeignKey(i => i.TicketTypeId).OnDelete(DeleteBehavior.Restrict);
    }
}
