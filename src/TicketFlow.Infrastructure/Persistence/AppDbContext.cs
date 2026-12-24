using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Domain.Entities;
using TicketFlow.Infrastructure.Identity;
using TicketFlow.Infrastructure.Payments;

namespace TicketFlow.Infrastructure.Persistence;

/// <summary>
/// The EF Core "unit of work": it represents a session with the database.
/// Each DbSet below becomes a table you can query with LINQ.
/// It inherits from IdentityDbContext, which adds the ASP.NET Core Identity
/// tables (AspNetUsers, AspNetRoles, AspNetUserRoles, ...). Keys are Guids.
/// </summary>
public class AppDbContext : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>, IDataProtectionKeyContext
{
    // The options (which database, connection string) are passed in by dependency injection.
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    /// <summary>The "categories" table.</summary>
    public DbSet<Category> Categories => Set<Category>();

    /// <summary>The "refresh_tokens" table (only hashes are stored).</summary>
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    /// <summary>The "organizer_profiles" table (organizer applications).</summary>
    public DbSet<OrganizerProfile> OrganizerProfiles => Set<OrganizerProfile>();

    /// <summary>The "events" table.</summary>
    public DbSet<Event> Events => Set<Event>();

    /// <summary>The "ticket_types" table.</summary>
    public DbSet<TicketType> TicketTypes => Set<TicketType>();

    /// <summary>The "event_staff" table (gate staff assigned to events).</summary>
    public DbSet<EventStaff> EventStaff => Set<EventStaff>();

    /// <summary>The "orders" table.</summary>
    public DbSet<Order> Orders => Set<Order>();

    /// <summary>The "order_items" table.</summary>
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();

    /// <summary>The "payment_events" table: Stripe webhook events already handled.</summary>
    public DbSet<PaymentEvent> PaymentEvents => Set<PaymentEvent>();

    /// <summary>The "tickets" table: one row per seat sold, each with a signed QR code.</summary>
    public DbSet<Ticket> Tickets => Set<Ticket>();

    /// <summary>The "check_ins" table: tickets scanned at the gate (one per ticket).</summary>
    public DbSet<CheckIn> CheckIns => Set<CheckIn>();
    public DbSet<PromoCode> PromoCodes => Set<PromoCode>();

    /// <summary>The "waitlist_entries" table: people queueing for sold-out ticket types.</summary>
    public DbSet<WaitlistEntry> WaitlistEntries => Set<WaitlistEntry>();

    /// <summary>Keys that sign email-confirmation links, so links still work after a restart.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Must run first: it configures all the Identity tables.
        base.OnModelCreating(modelBuilder);

        // Finds every IEntityTypeConfiguration<T> class in this project
        // (e.g. CategoryConfiguration, ApplicationUserConfiguration) and applies it.
        // This keeps table rules in small separate files instead of one huge method.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
