using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Domain.Constants;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.IntegrationTests.Infrastructure;

namespace TicketFlow.IntegrationTests.Events;

/// <summary>
/// The event catalogue cache (in-memory in tests, Redis in Docker): static data is cached,
/// seat numbers are always live, and an organizer's edit invalidates the cache at once.
/// </summary>
[Collection(ApiCollection.Name)]
public class CatalogCacheTests
{
    private readonly TicketFlowApiFactory _factory;

    public CatalogCacheTests(TicketFlowApiFactory factory) => _factory = factory;

    [Fact]
    public async Task EventDetail_IsCached_SeatsStayLive_AndAnOrganizerUpdateInvalidatesIt()
    {
        var organizer = await _factory.CreateLoggedInClientAsync(Roles.Organizer);
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventForAsync(organizer.UserId, capacity: 10);
        var anonymous = _factory.CreateClient();
        var url = $"/api/events/{eventId}";

        var first = await anonymous.GetFromJsonAsync<JsonElement>(url);
        var originalTitle = first.GetProperty("title").GetString();

        // Change the title BEHIND the app's back (ExecuteUpdate skips SaveChanges, so nothing
        // tells the cache). Still seeing the old title proves the answer came from the cache.
        await SetTitleDirectlyAsync(eventId, "Changed in the database only");
        (await anonymous.GetFromJsonAsync<JsonElement>(url)).GetProperty("title").GetString().Should().Be(originalTitle);

        // Seats are never cached: a reservation shows up immediately.
        var buyer = await _factory.CreateLoggedInClientAsync();
        (await buyer.Client.PostAsJsonAsync("/api/orders", new { items = new[] { new { ticketTypeId, quantity = 3 } } })).EnsureSuccessStatusCode();
        var afterBooking = await anonymous.GetFromJsonAsync<JsonElement>(url);
        afterBooking.GetProperty("ticketTypes")[0].GetProperty("available").GetInt32().Should().Be(7);
        afterBooking.GetProperty("ticketTypes")[0].GetProperty("held").GetInt32().Should().Be(3);

        // A real edit through the organizer API bumps the cache version: visible at once.
        var update = await organizer.Client.PutAsJsonAsync($"/api/organizer/events/{eventId}", new
        {
            categoryId = 1,
            title = "Updated by the organizer",
            description = "Integration test event",
            city = "Colombo",
            venue = "Test Venue",
            startsAt = DateTime.UtcNow.AddDays(30),
            endsAt = DateTime.UtcNow.AddDays(30).AddHours(3),
        });
        update.EnsureSuccessStatusCode();
        (await anonymous.GetFromJsonAsync<JsonElement>(url)).GetProperty("title").GetString().Should().Be("Updated by the organizer");
    }

    [Fact]
    public async Task EventList_IsCachedPerQuery_SeatsLeftStayLive_AndUpdatesInvalidate()
    {
        var organizer = await _factory.CreateLoggedInClientAsync(Roles.Organizer);
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventForAsync(organizer.UserId, capacity: 20);
        var anonymous = _factory.CreateClient();
        var title = (await anonymous.GetFromJsonAsync<JsonElement>($"/api/events/{eventId}")).GetProperty("title").GetString()!;
        var url = $"/api/events?search={Uri.EscapeDataString(title)}";

        var first = await anonymous.GetFromJsonAsync<JsonElement>(url);
        first.GetProperty("items").GetArrayLength().Should().Be(1);

        await SetTitleDirectlyAsync(eventId, title + " (db only)");
        var buyer = await _factory.CreateLoggedInClientAsync();
        (await buyer.Client.PostAsJsonAsync("/api/orders", new { items = new[] { new { ticketTypeId, quantity = 2 } } })).EnsureSuccessStatusCode();

        var cached = await anonymous.GetFromJsonAsync<JsonElement>(url);
        cached.GetProperty("items")[0].GetProperty("title").GetString().Should().Be(title, "the page is served from the cache");
        cached.GetProperty("items")[0].GetProperty("seatsLeft").GetInt32().Should().Be(18, "seat numbers are always read live");

        // Publishing a NEW event (any catalogue change through SaveChanges) makes all cached pages stale.
        await _factory.CreatePublishedEventForAsync(organizer.UserId, capacity: 5);
        var fresh = await anonymous.GetFromJsonAsync<JsonElement>(url);
        fresh.GetProperty("items")[0].GetProperty("title").GetString().Should().Be(title + " (db only)");
    }

    private async Task SetTitleDirectlyAsync(Guid eventId, string title)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Events.Where(e => e.Id == eventId).ExecuteUpdateAsync(s => s.SetProperty(e => e.Title, title));
    }
}
