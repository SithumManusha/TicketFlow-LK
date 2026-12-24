using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TicketFlow.Domain.Constants;
using TicketFlow.Domain.Entities;
using TicketFlow.Infrastructure.Identity;

namespace TicketFlow.Infrastructure.Persistence.Seed;

/// <summary>
/// DEVELOPMENT ONLY demo data: one organizer account and a handful of published
/// events around Sri Lanka, so the public search has something to show.
/// Program.cs calls this only when the environment is Development.
/// It is idempotent: running it again creates nothing new.
/// </summary>
public static class DevDataSeeder
{
    private const string OrganizerEmail = "organizer@ticketflow.lk";

    // Category ids from CategoryConfiguration's HasData seed.
    private const int Music = 1, Theatre = 2, Sports = 3, Workshop = 4, Campus = 5;

    /// <summary>One demo event: times are Sri Lanka local time (UTC+05:30).</summary>
    private sealed record DemoEvent(
        string Title, int CategoryId, string City, string Venue, string Description,
        DateTime StartsLocal, double Hours, (string Name, decimal Price, int Capacity)[] Tickets);

    private static readonly DemoEvent[] DemoEvents =
    {
        new("Colombo Jazz Festival 2026", Music, "Colombo", "Nelum Pokuna Theatre",
            "An evening of local and international jazz bands by the Beira Lake.",
            new DateTime(2026, 12, 19, 19, 0, 0), 4,
            new[] { ("General", 3500m, 400), ("VIP", 9500m, 80) }),

        new("Kandy Traditional Drumming Workshop", Workshop, "Kandy", "Kandy City Centre Auditorium",
            "Hands-on Geta Bera and Yak Bera drumming with master drummers from the hill country.",
            new DateTime(2027, 1, 9, 10, 0, 0), 3,
            new[] { ("Standard", 2000m, 60) }),

        new("Galle Fort Poetry & Theatre Night", Theatre, "Galle", "Galle Fort Hall",
            "Short plays and spoken-word poetry in Sinhala, Tamil and English inside the old fort.",
            new DateTime(2027, 1, 23, 18, 30, 0), 3,
            new[] { ("Standard", 2500m, 150), ("Front Row", 5000m, 30) }),

        new("Jaffna Music Festival 2027", Music, "Jaffna", "Duraiappah Stadium",
            "Carnatic fusion, baila and indie bands on one open-air stage in the north.",
            new DateTime(2027, 2, 6, 17, 0, 0), 5,
            new[] { ("General", 1500m, 1000), ("VIP", 5000m, 100), ("Student", 750m, 300) }),

        new("Colombo T20 Charity Cricket Match", Sports, "Colombo", "R. Premadasa Stadium",
            "Former national players face a celebrity XI to raise funds for rural schools.",
            new DateTime(2027, 2, 13, 14, 0, 0), 4,
            new[] { ("Grandstand", 1500m, 2000), ("Pavilion", 4500m, 300) }),

        new("AI in Sri Lanka: Developer Meetup", Workshop, "Colombo", "BMICH",
            "Talks and demos from local startups and university research teams.",
            new DateTime(2027, 2, 27, 9, 0, 0), 7,
            new[] { ("Early Bird", 1000m, 200), ("Regular", 1500m, 300) }),

        new("Kandy Sunset Acoustic Sessions", Music, "Kandy", "Queen's Hotel Ballroom",
            "Unplugged sets from Sri Lankan singer-songwriters overlooking the Kandy Lake.",
            new DateTime(2027, 3, 6, 18, 0, 0), 3,
            new[] { ("Standard", 3000m, 120) }),

        new("Unawatuna Beach Volleyball Open", Sports, "Galle", "Unawatuna Beach",
            "Two days of beach volleyball with teams from across the southern province.",
            new DateTime(2027, 3, 20, 8, 0, 0), 10,
            new[] { ("Day Pass", 1000m, 500), ("Weekend Pass", 1800m, 300) }),

        new("University of Jaffna Cultural Night", Campus, "Jaffna", "Kailasapathy Auditorium",
            "Bharatanatyam, folk music and drama performed by students.",
            new DateTime(2027, 3, 27, 18, 0, 0), 3,
            new[] { ("Student", 500m, 400), ("Public", 1000m, 200) })
    };

    private static readonly TimeSpan SriLankaOffset = TimeSpan.FromHours(5.5);

    public static async Task SeedAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DevDataSeeder));
        var configuration = provider.GetRequiredService<IConfiguration>();
        var userManager = provider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = provider.GetRequiredService<AppDbContext>();

        var password = configuration["Seed:OrganizerPassword"];
        if (string.IsNullOrWhiteSpace(password))
        {
            logger.LogInformation("Seed:OrganizerPassword not set; skipping demo events.");
            return;
        }

        // 1. The demo organizer account (email already confirmed).
        var organizer = await userManager.FindByEmailAsync(OrganizerEmail);
        if (organizer is null)
        {
            organizer = new ApplicationUser
            {
                UserName = OrganizerEmail,
                Email = OrganizerEmail,
                EmailConfirmed = true,
                FullName = "Lanka Live Events",
                CreatedAt = DateTime.UtcNow
            };

            var created = await userManager.CreateAsync(organizer, password);
            if (!created.Succeeded)
            {
                logger.LogError("Could not create demo organizer: {Errors}",
                    string.Join("; ", created.Errors.Select(e => e.Description)));
                return;
            }

            logger.LogInformation("Created demo organizer {Email}", OrganizerEmail);
        }

        foreach (var role in new[] { Roles.Attendee, Roles.Organizer })
        {
            if (!await userManager.IsInRoleAsync(organizer, role))
            {
                await userManager.AddToRoleAsync(organizer, role);
            }
        }

        // An approved organizer profile, as if an admin had approved the application.
        if (!await db.OrganizerProfiles.AnyAsync(p => p.UserId == organizer.Id))
        {
            var profile = new OrganizerProfile(organizer.Id, "Lanka Live Events", "+94112345678", DateTime.UtcNow);
            profile.Approve(DateTime.UtcNow);
            db.OrganizerProfiles.Add(profile);
        }

        // 2. Demo events (skip any title this organizer already has).
        var existingTitles = await db.Events
            .Where(e => e.OrganizerId == organizer.Id)
            .Select(e => e.Title)
            .ToListAsync();

        var now = DateTime.UtcNow;
        var added = 0;
        foreach (var demo in DemoEvents)
        {
            if (existingTitles.Contains(demo.Title))
            {
                continue;
            }

            var startsUtc = DateTime.SpecifyKind(demo.StartsLocal - SriLankaOffset, DateTimeKind.Utc);
            if (startsUtc <= now)
            {
                continue; // can't publish events in the past
            }

            var evt = Event.Create(organizer.Id, demo.CategoryId, demo.Title, demo.Description,
                demo.City, demo.Venue, startsUtc, startsUtc.AddHours(demo.Hours), now);

            foreach (var (name, price, capacity) in demo.Tickets)
            {
                evt.AddTicketType(name, price, capacity, now);
            }

            evt.Publish(now);
            db.Events.Add(evt);
            added++;
        }

        await db.SaveChangesAsync();
        if (added > 0)
        {
            logger.LogInformation("Seeded {Count} demo events", added);
        }

        // 3. Demo cover pictures for events that don't have one yet, or whose file is gone
        //    (free hosts wipe the disk on every restart).
        await AttachCoversAsync(provider, db, organizer.Id, logger);
    }

    /// <summary>
    /// Uploads the generated demo covers (abstract art, see Seed/covers) through the
    /// SAME code path an organizer's upload uses, so size/type checks and storage
    /// behave exactly like a real upload. File name = the event title as a "slug".
    /// </summary>
    private static async Task AttachCoversAsync(IServiceProvider provider, AppDbContext db, Guid organizerId, ILogger logger)
    {
        var coversDir = Path.Combine(AppContext.BaseDirectory, "SeedCovers");
        if (!Directory.Exists(coversDir))
        {
            return;
        }

        var webRoot = provider.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        var withoutImage = (await db.Events
                .Where(e => e.OrganizerId == organizerId)
                .Select(e => new { e.Id, e.Title, e.ImageUrl })
                .ToListAsync())
            .Where(e => e.ImageUrl == null
                || (webRoot != null && !File.Exists(Path.Combine(webRoot, e.ImageUrl.TrimStart('/')))))
            .ToList();

        var events = provider.GetRequiredService<TicketFlow.Application.Events.IOrganizerEventService>();
        foreach (var evt in withoutImage)
        {
            var file = Path.Combine(coversDir, Slug(evt.Title) + ".png");
            if (!File.Exists(file))
            {
                continue;
            }

            await using var stream = File.OpenRead(file);
            var result = await events.SetImageAsync(organizerId, evt.Id, stream, Path.GetFileName(file), stream.Length);
            if (!result.Succeeded)
            {
                logger.LogWarning("Could not attach demo cover to {Title}", evt.Title);
            }
        }
    }

    /// <summary>"Galle Fort Poetry &amp; Theatre Night" â†’ "galle-fort-poetry-theatre-night".</summary>
    internal static string Slug(string title)
    {
        var parts = System.Text.RegularExpressions.Regex.Split(title.ToLowerInvariant(), "[^a-z0-9]+")
            .Where(p => p.Length > 0);
        return string.Join('-', parts);
    }
}
