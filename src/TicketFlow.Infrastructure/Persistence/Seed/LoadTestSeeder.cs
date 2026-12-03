using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TicketFlow.Domain.Constants;
using TicketFlow.Domain.Entities;
using TicketFlow.Infrastructure.Identity;

namespace TicketFlow.Infrastructure.Persistence.Seed;

/// <summary>
/// LOAD TEST ONLY data (see docs/load-test.md). Program.cs calls this only when the
/// environment is "LoadTest", never in Development or Production.
///
///  - <see cref="SeedUsersAsync"/> makes N confirmed attendee accounts
///    (loadtest-001@loadtest.local ...) plus one approved organizer who owns the
///    test events. All of them get the password from LoadTest:UserPassword. Running it
///    again creates only the missing users and re-sets everyone's password, so a new
///    random password per run is fine.
///  - <see cref="CreateSpikeEventAsync"/> makes a FRESH published event with one ticket
///    type of a given capacity, so every spike run starts from an empty event.
/// </summary>
public static class LoadTestSeeder
{
    public const string EmailDomain = "loadtest.local";
    public const string OrganizerEmail = "loadtest-organizer@" + EmailDomain;

    /// <summary>"loadtest-007@loadtest.local" for number 7 (k6 builds the same names).</summary>
    public static string UserEmail(int number) => $"loadtest-{number:D3}@{EmailDomain}";

    public static async Task SeedUsersAsync(IServiceProvider services, int userCount, string password)
    {
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(LoadTestSeeder));
        var userManager = provider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = provider.GetRequiredService<AppDbContext>();

        // 1. The organizer who owns the spike events (approved, like DevDataSeeder's).
        var organizer = await EnsureUserAsync(userManager, OrganizerEmail, "Load Test Organizer", Roles.Organizer);
        if (!await db.OrganizerProfiles.AnyAsync(p => p.UserId == organizer.Id))
        {
            var profile = new OrganizerProfile(organizer.Id, "Load Test Organizer", "+94110000000", DateTime.UtcNow);
            profile.Approve(DateTime.UtcNow);
            db.OrganizerProfiles.Add(profile);
            await db.SaveChangesAsync();
        }

        // 2. The buyers. Only the missing ones are created (fast on a second start).
        var existing = await db.Users
            .Where(u => u.Email!.EndsWith("@" + EmailDomain))
            .Select(u => u.Email!)
            .ToListAsync();
        var existingSet = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);

        var created = 0;
        for (var i = 1; i <= userCount; i++)
        {
            var email = UserEmail(i);
            if (!existingSet.Contains(email))
            {
                await EnsureUserAsync(userManager, email, $"Load Test User {i}", Roles.Attendee);
                created++;
            }
        }

        // 3. Everyone gets the password of THIS run. Hashing is slow on purpose (it protects
        //    real passwords), so we hash ONCE and give all test users the same hash with
        //    one UPDATE instead of 500 slow hash calls. Never do this for real accounts.
        var hash = userManager.PasswordHasher.HashPassword(organizer, password);
        await db.Users
            .Where(u => u.Email!.EndsWith("@" + EmailDomain))
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, hash));

        logger.LogWarning("LoadTest: {Created} new test users ({Total} in total) are ready", created, userCount);
    }

    /// <summary>A brand-new published event (starts in 30 days) with one ticket type.</summary>
    public static async Task<(Guid EventId, Guid TicketTypeId)> CreateSpikeEventAsync(
        IServiceProvider services, int capacity, decimal priceLkr = 1000m)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var organizerId = await db.Users
            .Where(u => u.Email == OrganizerEmail)
            .Select(u => u.Id)
            .SingleAsync(); // throws if SeedUsersAsync never ran: a clear setup mistake

        var now = DateTime.UtcNow;
        var starts = now.AddDays(30);
        var evt = Event.Create(organizerId, categoryId: 1,
            title: $"Load Test Spike {now:yyyy-MM-dd HH:mm:ss}",
            description: "Created by the k6 load test. Safe to ignore.",
            city: "Colombo", venue: "Load Test Arena",
            startsAt: starts, endsAt: starts.AddHours(3), nowUtc: now);
        var ticketType = evt.AddTicketType("General", priceLkr, capacity, now);
        evt.Publish(now);

        db.Events.Add(evt);
        await db.SaveChangesAsync();
        return (evt.Id, ticketType.Id);
    }

    /// <summary>Seats as the database sees them right now (no cache): for checking the result.</summary>
    public static async Task<(int Capacity, int Sold, int Held)?> GetSeatCountsAsync(IServiceProvider services, Guid ticketTypeId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.TicketTypes.AsNoTracking()
            .Where(t => t.Id == ticketTypeId)
            .Select(t => new { t.Capacity, t.Sold, t.Held })
            .SingleOrDefaultAsync();
        return row is null ? null : (row.Capacity, row.Sold, row.Held);
    }

    private static async Task<ApplicationUser> EnsureUserAsync(
        UserManager<ApplicationUser> userManager, string email, string fullName, string role)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true, // "confirmed" users: they can log in straight away
                FullName = fullName,
                CreatedAt = DateTime.UtcNow
            };

            // No password here: it is set for all test users at once afterwards.
            var result = await userManager.CreateAsync(user);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Could not create load test user {email}: {string.Join("; ", result.Errors.Select(e => e.Description))}");
            }
        }

        if (!await userManager.IsInRoleAsync(user, role))
        {
            await userManager.AddToRoleAsync(user, role);
        }

        if (role != Roles.Attendee && !await userManager.IsInRoleAsync(user, Roles.Attendee))
        {
            await userManager.AddToRoleAsync(user, Roles.Attendee);
        }

        return user;
    }
}
