using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Application.Abstractions;
using TicketFlow.Domain.Constants;
using TicketFlow.Domain.Entities;
using TicketFlow.Infrastructure.Identity;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.IntegrationTests.Infrastructure;

/// <summary>
/// Helpers that put test data straight into the database (much faster than going
/// through the HTTP endpoints, and lets each test focus on what it really checks).
/// Every helper uses unique emails/ids, so tests never interfere with each other.
/// </summary>
public static class TestData
{
    /// <summary>Creates a user with a confirmed email and the Attendee role. Returns the user id.</summary>
    public static async Task<Guid> CreateUserAsync(this TicketFlowApiFactory factory, string? password = null)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var email = $"user-{Guid.NewGuid():N}@test.lk";
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = "Test User",
            CreatedAt = DateTime.UtcNow
        };

        // No password = much faster (no hashing) when we only call services directly.
        var created = password is null ? await users.CreateAsync(user) : await users.CreateAsync(user, password);
        if (!created.Succeeded)
        {
            throw new InvalidOperationException(string.Join("; ", created.Errors.Select(e => e.Description)));
        }

        await users.AddToRoleAsync(user, Roles.Attendee);
        return user.Id;
    }

    /// <summary>Creates many users (one after another).</summary>
    public static async Task<List<Guid>> CreateUsersAsync(this TicketFlowApiFactory factory, int count)
    {
        var ids = new List<Guid>(count);
        for (var i = 0; i < count; i++)
        {
            ids.Add(await factory.CreateUserAsync());
        }
        return ids;
    }

    /// <summary>
    /// Creates a PUBLISHED event (starting in 30 days) with one ticket type of the
    /// given capacity. Returns the event id and the ticket type id.
    /// </summary>
    public static async Task<(Guid EventId, Guid TicketTypeId)> CreatePublishedEventAsync(
        this TicketFlowApiFactory factory, int capacity, decimal priceLkr = 1500m)
    {
        var organizerId = await factory.CreateUserAsync();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var now = DateTime.UtcNow;
        var evt = Event.Create(organizerId, categoryId: 1, $"Test Event {Guid.NewGuid():N}", "Integration test event",
            "Colombo", "Test Venue", now.AddDays(30), now.AddDays(30).AddHours(3), now);
        var ticketType = evt.AddTicketType("General", priceLkr, capacity, now);
        evt.Publish(now);

        db.Events.Add(evt);
        await db.SaveChangesAsync();
        return (evt.Id, ticketType.Id);
    }

    /// <summary>Reads the ticket type row fresh from the database (not from any cache).</summary>
    public static async Task<TicketType> GetTicketTypeAsync(this TicketFlowApiFactory factory, Guid ticketTypeId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.TicketTypes.AsNoTracking().SingleAsync(t => t.Id == ticketTypeId);
    }

    /// <summary>Creates a PUBLISHED event owned by a specific organizer.</summary>
    public static async Task<(Guid EventId, Guid TicketTypeId)> CreatePublishedEventForAsync(
        this TicketFlowApiFactory factory, Guid organizerId, int capacity, decimal priceLkr = 1500m, DateTime? startsAt = null)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var now = DateTime.UtcNow;
        var start = startsAt ?? now.AddDays(30);
        var evt = Event.Create(organizerId, categoryId: 1, $"Test Event {Guid.NewGuid():N}", "Integration test event",
            "Colombo", "Test Venue", start, start.AddHours(3), now);
        var ticketType = evt.AddTicketType("General", priceLkr, capacity, now);
        evt.Publish(now);

        db.Events.Add(evt);
        await db.SaveChangesAsync();
        return (evt.Id, ticketType.Id);
    }

    /// <summary>Adds roles to an existing user.</summary>
    public static async Task AddRolesAsync(this TicketFlowApiFactory factory, Guid userId, params string[] roles)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByIdAsync(userId.ToString());
        foreach (var role in roles)
        {
            if (!await users.IsInRoleAsync(user!, role))
            {
                await users.AddToRoleAsync(user!, role);
            }
        }
    }

    /// <summary>Assigns a user as gate staff for an event (row in event_staff).</summary>
    public static async Task AssignStaffAsync(this TicketFlowApiFactory factory, Guid eventId, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.EventStaff.Add(new EventStaff(eventId, userId, DateTime.UtcNow));
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Creates a PAID order with <paramref name="count"/> issued tickets for a buyer,
    /// directly in the database (as if the Stripe webhook had already run).
    /// </summary>
    public static async Task<List<Ticket>> IssuePaidTicketsAsync(
        this TicketFlowApiFactory factory, Guid eventId, Guid ticketTypeId, Guid buyerId, int count)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var signer = scope.ServiceProvider.GetRequiredService<IQrSigner>();

        var now = DateTime.UtcNow;
        var ticketType = await db.TicketTypes.SingleAsync(t => t.Id == ticketTypeId);
        ticketType.Hold(count);
        ticketType.ConfirmSale(count);

        var order = Order.CreatePending(buyerId, eventId, new[] { (ticketTypeId, count, ticketType.PriceLkr) }, now);
        order.MarkPaid($"pi_test_{Guid.NewGuid():N}", now);
        db.Orders.Add(order);

        var tickets = Enumerable.Range(0, count)
            .Select(_ => Ticket.Issue(order.Id, eventId, ticketTypeId, buyerId, now, signer.Sign))
            .ToList();
        db.Tickets.AddRange(tickets);

        await db.SaveChangesAsync();
        return tickets;
    }

    /// <summary>Changes a user's display name and email (e.g. to test CSV escaping).</summary>
    public static async Task SetNameAndEmailAsync(this TicketFlowApiFactory factory, Guid userId, string fullName, string email)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        user.FullName = fullName;
        user.Email = email;
        user.NormalizedEmail = email.ToUpperInvariant();
        await db.SaveChangesAsync();
    }

    /// <summary>All tickets issued for an order.</summary>
    public static async Task<List<Ticket>> GetTicketsForOrderAsync(this TicketFlowApiFactory factory, Guid orderId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Tickets.AsNoTracking().Where(t => t.OrderId == orderId).ToListAsync();
    }

    /// <summary>Counts orders for an event (all statuses).</summary>
    public static async Task<int> CountOrdersAsync(this TicketFlowApiFactory factory, Guid eventId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Orders.CountAsync(o => o.EventId == eventId);
    }
}
