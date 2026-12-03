using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.Infrastructure.Persistence.Seed;
using TicketFlow.IntegrationTests.Infrastructure;

namespace TicketFlow.IntegrationTests.LoadTest;

/// <summary>
/// The helpers the k6 load test relies on (docs/load-test.md): the LoadTest-only seed and
/// endpoints, and a small version of the spike scenario (many buyers, few seats) run
/// through them, to prove the k6 numbers check the right thing.
/// </summary>
[Collection(ApiCollection.Name)]
public class LoadTestSetupTests
{
    private const int Users = 25;
    private readonly TicketFlowApiFactory _factory;

    public LoadTestSetupTests(TicketFlowApiFactory factory) => _factory = factory;

    /// <summary>A copy of the test API running in the LoadTest environment.</summary>
    private WebApplicationFactory<Program> LoadTestApi(string password) =>
        _factory.WithWebHostBuilder(b =>
        {
            b.UseEnvironment("LoadTest");
            b.UseSetting("LoadTest:UserCount", Users.ToString());
            b.UseSetting("LoadTest:UserPassword", password);
        });

    private static string NewPassword() => "Lt-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12));

    [Fact]
    public async Task OutsideLoadTestEnvironment_TheEndpointsDoNotExist()
    {
        var client = _factory.CreateClient(); // "Testing" environment

        var response = await client.PostAsync("/api/loadtest/spike-event?capacity=5", null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Endpoints_NeedTheLoadTestKey()
    {
        using var api = LoadTestApi(NewPassword());
        var client = api.CreateClient();

        var response = await client.PostAsync("/api/loadtest/spike-event?capacity=5", null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Spike_ManySeededUsersFewSeats_ExactlyCapacityWinAndDbCountsMatch()
    {
        var password = NewPassword();
        using var api = LoadTestApi(password);
        var admin = api.CreateClient();
        admin.DefaultRequestHeaders.Add("X-LoadTest-Key", password);

        // A fresh 10-seat event made by the helper endpoint.
        var spike = await (await admin.PostAsync("/api/loadtest/spike-event?capacity=10", null))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
        var ticketTypeId = spike.GetProperty("ticketTypeId").GetGuid();

        // All 25 seeded users log in with the password of this run...
        var buyers = await Task.WhenAll(Enumerable.Range(1, Users).Select(async i =>
        {
            var client = api.CreateClient();
            var login = await client.PostAsJsonAsync("/api/auth/login",
                new { email = LoadTestSeeder.UserEmail(i), password });
            login.StatusCode.Should().Be(HttpStatusCode.OK, $"seeded user {i} must be able to log in");
            var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return client;
        }));

        // ...and all reserve 1 seat at the same moment. Like the k6 script, a buyer told
        // "too busy" tries again; "sold out" is final.
        var statuses = await Task.WhenAll(buyers.Select(b => ReserveWithRetryAsync(b, ticketTypeId)));

        statuses.Count(s => s == HttpStatusCode.Created).Should().Be(10);
        statuses.Count(s => s == HttpStatusCode.Conflict).Should().Be(Users - 10);

        var counts = await admin.GetFromJsonAsync<JsonElement>($"/api/loadtest/ticket-types/{ticketTypeId}");
        counts.GetProperty("soldPlusHeld").GetInt32().Should().Be(10);
        counts.GetProperty("capacity").GetInt32().Should().Be(10);
    }

    [Fact]
    public async Task SeedingAgain_CreatesNoDuplicates_AndSwitchesToTheNewPassword()
    {
        var first = NewPassword();
        using (var api = LoadTestApi(first))
        {
            api.CreateClient(); // starting the app runs the seed
        }

        var second = NewPassword();
        using var again = LoadTestApi(second);
        var client = again.CreateClient();

        using (var scope = again.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var count = await db.Users.CountAsync(u => u.Email!.EndsWith("@" + LoadTestSeeder.EmailDomain));
            count.Should().Be(Users + 1); // the buyers + the organizer, once each
        }

        (await client.PostAsJsonAsync("/api/auth/login", new { email = LoadTestSeeder.UserEmail(1), password = first }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync("/api/auth/login", new { email = LoadTestSeeder.UserEmail(1), password = second }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static async Task<HttpStatusCode> ReserveWithRetryAsync(HttpClient client, Guid ticketTypeId)
    {
        for (var attempt = 1; ; attempt++)
        {
            var response = await client.PostAsJsonAsync("/api/orders",
                new { items = new[] { new { ticketTypeId, quantity = 1 } } });
            if (response.StatusCode != HttpStatusCode.Conflict || attempt == 10)
            {
                return response.StatusCode;
            }

            var detail = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
            if (detail is null || !detail.Contains("try again", StringComparison.OrdinalIgnoreCase))
            {
                return response.StatusCode; // sold out: final answer
            }

            await Task.Delay(Random.Shared.Next(20, 100) * attempt);
        }
    }
}
