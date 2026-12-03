using System.Security.Cryptography;
using System.Text;
using TicketFlow.Infrastructure.Persistence.Seed;

namespace TicketFlow.Api.LoadTest;

/// <summary>
/// Helpers for the k6 load test (load-tests/*.js, docs/load-test.md).
///
/// EVERYTHING here is switched on ONLY when ASPNETCORE_ENVIRONMENT is "LoadTest".
/// In Development and Production these endpoints do not exist at all (404), and the
/// 500 test users are never created. appsettings.LoadTest.json also relaxes the
/// login rate limit there, because 500 users log in from one machine (one IP).
///
/// Endpoints (they need the header X-LoadTest-Key = LoadTest:UserPassword):
///   POST /api/loadtest/spike-event?capacity=100   a fresh event to fight over
///   GET  /api/loadtest/ticket-types/{id}          capacity / sold / held straight from the DB
/// </summary>
public static class LoadTestSetup
{
    public const string EnvironmentName = "LoadTest";
    private const string KeyHeader = "X-LoadTest-Key";

    public static bool IsLoadTest(this IHostEnvironment environment) => environment.IsEnvironment(EnvironmentName);

    /// <summary>Creates the test users at startup (only in the LoadTest environment).</summary>
    public static async Task SeedLoadTestDataAsync(this WebApplication app)
    {
        var password = RequiredPassword(app.Configuration);
        var userCount = app.Configuration.GetValue("LoadTest:UserCount", 500);
        await LoadTestSeeder.SeedUsersAsync(app.Services, userCount, password);
    }

    public static void MapLoadTestEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/loadtest")
            .AddEndpointFilter(async (context, next) =>
            {
                // A small extra lock: even in a LoadTest deployment, only the k6 script
                // (which knows the test password) can create events or read counts.
                var expected = RequiredPassword(context.HttpContext.RequestServices.GetRequiredService<IConfiguration>());
                var given = context.HttpContext.Request.Headers[KeyHeader].ToString();
                return SameText(given, expected) ? await next(context) : Results.Unauthorized();
            })
            .ExcludeFromDescription(); // not in Swagger

        group.MapPost("/spike-event", async (int? capacity, IServiceProvider services) =>
        {
            var seats = Math.Clamp(capacity ?? 100, 1, 100_000);
            var (eventId, ticketTypeId) = await LoadTestSeeder.CreateSpikeEventAsync(services, seats);
            return Results.Ok(new { eventId, ticketTypeId, capacity = seats });
        });

        group.MapGet("/ticket-types/{id:guid}", async (Guid id, IServiceProvider services) =>
        {
            var counts = await LoadTestSeeder.GetSeatCountsAsync(services, id);
            return counts is { } c
                ? Results.Ok(new { capacity = c.Capacity, sold = c.Sold, held = c.Held, soldPlusHeld = c.Sold + c.Held })
                : Results.NotFound();
        });
    }

    private static string RequiredPassword(IConfiguration configuration)
    {
        var password = configuration["LoadTest:UserPassword"];
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
        {
            throw new InvalidOperationException(
                "LoadTest:UserPassword must be set (8+ characters) in the LoadTest environment. See docs/load-test.md.");
        }

        return password;
    }

    /// <summary>Compares in constant time, so the answer time doesn't leak how much matched.</summary>
    private static bool SameText(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
