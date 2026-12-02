using System.Net;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Domain.Constants;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.IntegrationTests.Infrastructure;

namespace TicketFlow.IntegrationTests.Events;

/// <summary>Organizer sales stats, attendee list and CSV export (owner only).</summary>
[Collection(ApiCollection.Name)]
public class OrganizerReportTests
{
    private readonly TicketFlowApiFactory _factory;

    public OrganizerReportTests(TicketFlowApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Stats_AddUpSalesRevenueCheckInsAndHolds()
    {
        var setup = await EventWithSalesAsync();

        var stats = await setup.Organizer.Client.GetFromJsonAsync<StatsForTest>($"/api/organizer/events/{setup.EventId}/stats");

        stats!.Capacity.Should().Be(100 + 20);
        stats.TicketsSold.Should().Be(3 + 2);
        stats.TicketsHeld.Should().Be(1);                    // one Pending reservation
        stats.Available.Should().Be(120 - 5 - 1);
        stats.RevenueLkr.Should().Be(3 * 1500m + 2 * 5000m); // only PAID orders count
        stats.CheckedIn.Should().Be(1);

        var general = stats.TicketTypes.Single(t => t.Name == "General");
        general.Should().BeEquivalentTo(new { Sold = 3, Held = 1, Available = 96, RevenueLkr = 4500m });
        stats.TicketTypes.Single(t => t.Name == "VIP").RevenueLkr.Should().Be(10000m);

        stats.SalesPerDay.Should().HaveCount(30);
        stats.SalesPerDay[^1].Tickets.Should().Be(5); // all paid "today"
        stats.SalesPerDay[^1].RevenueLkr.Should().Be(14500m);
    }

    [Fact]
    public async Task Attendees_ArePagedAndSearchable()
    {
        var setup = await EventWithSalesAsync();
        var api = setup.Organizer.Client;

        var all = await api.GetFromJsonAsync<PageForTest>($"/api/organizer/events/{setup.EventId}/attendees?page=1&pageSize=2");
        all!.TotalCount.Should().Be(5);
        all.TotalPages.Should().Be(3);
        all.Items.Should().HaveCount(2);

        var nimal = await api.GetFromJsonAsync<PageForTest>($"/api/organizer/events/{setup.EventId}/attendees?search=nimal");
        nimal!.Items.Should().HaveCount(3).And.OnlyContain(a => a.HolderName == "Nimal Perera" && a.TicketType == "General" && a.PaidAt != null);
        nimal.Items.Count(a => a.CheckedInAt != null).Should().Be(1);

        var byEmail = await api.GetFromJsonAsync<PageForTest>($"/api/organizer/events/{setup.EventId}/attendees?search=SURESH@");
        byEmail!.TotalCount.Should().Be(2);
    }

    [Fact]
    public async Task Csv_HasBomHeaderEscapingAndInjectionGuard()
    {
        var setup = await EventWithSalesAsync(vipHolderName: "=HYPERLINK(\"http://evil\",\"click\")");

        var response = await setup.Organizer.Client.GetAsync($"/api/organizer/events/{setup.EventId}/attendees.csv");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        response.Content.Headers.ContentDisposition!.FileName!.Trim('"').Should().Be($"{setup.Slug}-attendees.csv");

        var bytes = await response.Content.ReadAsByteArrayAsync();
        bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF); // UTF-8 BOM for Excel
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        lines[0].Should().StartWith("Holder name,Email,Ticket type,Order id,Ticket id,Paid at");
        lines.Should().HaveCount(1 + 5);
        // The formula is neutralised with a ' and quoted because it contains quotes and a comma.
        text.Should().Contain("\"'=HYPERLINK(\"\"http://evil\"\",\"\"click\"\")\"");
        text.Should().Contain("Nimal Perera");
    }

    [Fact]
    public async Task Csv_KeepsSinhalaNamesIntact()
    {
        var setup = await EventWithSalesAsync(vipHolderName: "සුරේෂ් සිල්වා");

        var bytes = await (await setup.Organizer.Client.GetAsync($"/api/organizer/events/{setup.EventId}/attendees.csv")).Content.ReadAsByteArrayAsync();

        Encoding.UTF8.GetString(bytes).Should().Contain("සුරේෂ් සිල්වා");
    }

    [Fact]
    public async Task OtherOrganizer_Gets404_OnStatsAttendeesAndCsv()
    {
        var setup = await EventWithSalesAsync();
        var stranger = await _factory.CreateLoggedInClientAsync(Roles.Organizer);

        foreach (var path in new[] { "stats", "attendees", "attendees.csv" })
        {
            (await stranger.Client.GetAsync($"/api/organizer/events/{setup.EventId}/{path}")).StatusCode.Should().Be(HttpStatusCode.NotFound, path);
        }
    }

    // ------------------------------------------------------------------ helpers

    private sealed record Setup(LoggedInClient Organizer, Guid EventId, string Slug);

    /// <summary>
    /// An event with General (100 x LKR 1,500) and VIP (20 x LKR 5,000):
    /// Nimal bought 3 General (one checked in), Suresh bought 2 VIP, one General is held (Pending).
    /// </summary>
    private async Task<Setup> EventWithSalesAsync(string vipHolderName = "Suresh Silva")
    {
        var organizer = await _factory.CreateLoggedInClientAsync(Roles.Organizer);
        var (eventId, generalId) = await _factory.CreatePublishedEventForAsync(organizer.UserId, capacity: 100, priceLkr: 1500m);
        var vipId = await (await organizer.Client.PostAsJsonAsync($"/api/organizer/events/{eventId}/ticket-types", new { name = "VIP", priceLkr = 5000, capacity = 20 }))
            .Content.ReadFromJsonAsync<IdOnly>();

        var nimal = await _factory.CreateUserAsync();
        await _factory.SetNameAndEmailAsync(nimal, "Nimal Perera", $"nimal-{Guid.NewGuid():N}@test.lk");
        var suresh = await _factory.CreateUserAsync();
        await _factory.SetNameAndEmailAsync(suresh, vipHolderName, $"suresh@{Guid.NewGuid():N}.lk");

        var nimalTickets = await _factory.IssuePaidTicketsAsync(eventId, generalId, nimal, count: 3);
        await _factory.IssuePaidTicketsAsync(eventId, vipId!.Id, suresh, count: 2);

        // One check-in, one pending reservation.
        (await organizer.Client.PostAsJsonAsync("/api/checkin", new { qrPayload = nimalTickets[0].Code, eventId })).StatusCode.Should().Be(HttpStatusCode.OK);
        var buyer = await _factory.CreateLoggedInClientAsync();
        (await buyer.Client.PostAsJsonAsync("/api/orders", new { items = new[] { new { ticketTypeId = generalId, quantity = 1 } } }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        using var scope = _factory.Services.CreateScope();
        var title = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Events.Where(e => e.Id == eventId).Select(e => e.Title).SingleAsync();
        return new Setup(organizer, eventId, TicketFlow.Application.Common.Csv.Slug(title));
    }

    private sealed record IdOnly(Guid Id);
    private sealed record TypeStatsForTest(string Name, int Sold, int Held, int Available, decimal RevenueLkr);
    private sealed record DayForTest(DateOnly Date, int Tickets, decimal RevenueLkr);
    private sealed record StatsForTest(int Capacity, int TicketsSold, int TicketsHeld, int Available, decimal RevenueLkr, int CheckedIn,
        List<TypeStatsForTest> TicketTypes, List<DayForTest> SalesPerDay);
    private sealed record AttendeeForTest(string HolderName, string Email, string TicketType, DateTime? PaidAt, DateTime? CheckedInAt);
    private sealed record PageForTest(List<AttendeeForTest> Items, int TotalCount, int TotalPages);
}
