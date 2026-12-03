using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Application.Waitlist;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Jobs;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.IntegrationTests.Infrastructure;

namespace TicketFlow.IntegrationTests.Waitlist;

/// <summary>
/// The waitlist: joining rules, first-come-first-served offers when seats come back,
/// expired offers passing to the next person, and no double offers under concurrency.
/// The tests run ProcessWaitlistJob themselves (Hangfire is off in tests).
/// </summary>
[Collection(ApiCollection.Name)]
public class WaitlistTests
{
    private readonly TicketFlowApiFactory _factory;

    public WaitlistTests(TicketFlowApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Join_OnlyWhenSoldOut_OncePerPerson_WithPositionInLine()
    {
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 2);
        var a = await _factory.CreateLoggedInClientAsync();
        var b = await _factory.CreateLoggedInClientAsync();

        // 2 seats free: no waitlist, just book.
        (await JoinAsync(a, eventId, ticketTypeId, 1)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        await HoldAllSeatsAsync(ticketTypeId, 2);

        var first = await JoinAsync(a, eventId, ticketTypeId, 1);
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("position").GetInt32().Should().Be(1);

        var second = await JoinAsync(b, eventId, ticketTypeId, 2);
        (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("position").GetInt32().Should().Be(2);

        // Same person again -> 409; more than 4 -> 400.
        (await JoinAsync(a, eventId, ticketTypeId, 1)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var c = await _factory.CreateLoggedInClientAsync();
        (await JoinAsync(c, eventId, ticketTypeId, 5)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CancelledOrder_SeatsAreOfferedFirstComeFirstServed()
    {
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 1);
        var holder = await _factory.CreateLoggedInClientAsync();
        var order = await ReserveAsync(holder, ticketTypeId, 1);
        var a = await _factory.CreateLoggedInClientAsync();
        var b = await _factory.CreateLoggedInClientAsync();
        (await JoinAsync(a, eventId, ticketTypeId, 1)).EnsureSuccessStatusCode();
        (await JoinAsync(b, eventId, ticketTypeId, 1)).EnsureSuccessStatusCode();

        // The holder gives up: the seat comes back and a waitlist run is queued.
        (await holder.Client.DeleteAsync($"/api/orders/{order}")).EnsureSuccessStatusCode();
        _factory.Jobs.WaitlistRunsQueued.Should().Contain(ticketTypeId);

        (await RunJobAsync(ticketTypeId)).Should().Be(1);

        // A (first in line) got a 15-minute Pending order holding the seat; B is now next.
        var mineA = await MyWaitlistAsync(a);
        mineA.Status.Should().Be(WaitlistStatus.Offered);
        mineA.OfferOrderId.Should().NotBeNull();
        mineA.OfferExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddMinutes(WaitlistEntry.OfferMinutes), TimeSpan.FromMinutes(1));
        var offered = await a.Client.GetFromJsonAsync<JsonElement>($"/api/orders/{mineA.OfferOrderId}");
        offered.GetProperty("status").GetString().Should().Be("Pending");

        var mineB = await MyWaitlistAsync(b);
        mineB.Status.Should().Be(WaitlistStatus.Waiting);
        mineB.Position.Should().Be(1);

        (await _factory.GetTicketTypeAsync(ticketTypeId)).Held.Should().Be(1);
        _factory.Emails.To(a.Email).Should().Contain(m => m.Subject.Contains("waitlist seats"));
        _factory.Emails.To(b.Email).Should().NotContain(m => m.Subject.Contains("waitlist seats"));

        // Running again changes nothing (no seats left).
        (await RunJobAsync(ticketTypeId)).Should().Be(0);
    }

    [Fact]
    public async Task ExpiredOffer_GoesToTheNextPerson()
    {
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 1);
        var holder = await _factory.CreateLoggedInClientAsync();
        var order = await ReserveAsync(holder, ticketTypeId, 1);
        var a = await _factory.CreateLoggedInClientAsync();
        var b = await _factory.CreateLoggedInClientAsync();
        (await JoinAsync(a, eventId, ticketTypeId, 1)).EnsureSuccessStatusCode();
        (await JoinAsync(b, eventId, ticketTypeId, 1)).EnsureSuccessStatusCode();
        (await holder.Client.DeleteAsync($"/api/orders/{order}")).EnsureSuccessStatusCode();
        await RunJobAsync(ticketTypeId);
        var offerA = (await MyWaitlistAsync(a)).OfferOrderId!.Value;

        // A doesn't pay: move the offer's deadline into the past and let the hold expire.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Orders.Where(o => o.Id == offerA)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)));
            await scope.ServiceProvider.GetRequiredService<ReleaseExpiredHoldsJob>().RunAsync(CancellationToken.None);
        }

        (await RunJobAsync(ticketTypeId)).Should().Be(1);

        (await LoadEntryAsync(a.UserId, ticketTypeId)).Status.Should().Be(WaitlistStatus.Expired);
        var mineB = await MyWaitlistAsync(b);
        mineB.Status.Should().Be(WaitlistStatus.Offered);
        mineB.OfferOrderId.Should().NotBe(offerA);
        (await _factory.GetTicketTypeAsync(ticketTypeId)).Held.Should().Be(1, "the seat is held once, for B");
    }

    [Fact]
    public async Task PaidOffer_IsAccepted()
    {
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 1);
        var holder = await _factory.CreateLoggedInClientAsync();
        var order = await ReserveAsync(holder, ticketTypeId, 1);
        var a = await _factory.CreateLoggedInClientAsync();
        (await JoinAsync(a, eventId, ticketTypeId, 1)).EnsureSuccessStatusCode();
        (await holder.Client.DeleteAsync($"/api/orders/{order}")).EnsureSuccessStatusCode();
        await RunJobAsync(ticketTypeId);
        var offer = (await MyWaitlistAsync(a)).OfferOrderId!.Value;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var paid = await db.Orders.SingleAsync(o => o.Id == offer);
            paid.MarkPaid("pi_test_waitlist", DateTime.UtcNow);
            await db.SaveChangesAsync();
        }

        (await MyWaitlistAsync(a)).Status.Should().Be(WaitlistStatus.Accepted, "the list shows the truth before the job tidies up");
        await RunJobAsync(ticketTypeId);
        (await LoadEntryAsync(a.UserId, ticketTypeId)).Status.Should().Be(WaitlistStatus.Accepted);
    }

    [Fact]
    public async Task TwoSeatReleasesAtOnce_NobodyIsOfferedTwice()
    {
        const int seats = 3;
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: seats);
        var holder = await _factory.CreateLoggedInClientAsync();
        var order = await ReserveAsync(holder, ticketTypeId, seats);
        var waiters = new List<LoggedInClient>();
        for (var i = 0; i < 5; i++)
        {
            var w = await _factory.CreateLoggedInClientAsync();
            (await JoinAsync(w, eventId, ticketTypeId, 1)).EnsureSuccessStatusCode();
            waiters.Add(w);
        }

        (await holder.Client.DeleteAsync($"/api/orders/{order}")).EnsureSuccessStatusCode();

        // Several queued runs start at the same moment (each in its own scope, like Hangfire workers).
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runs = Enumerable.Range(0, 4).Select(async _ =>
        {
            await start.Task;
            return await RunJobAsync(ticketTypeId);
        }).ToList();
        start.SetResult();
        var made = await Task.WhenAll(runs);

        made.Sum().Should().Be(seats, "exactly one offer per free seat in total");
        using var check = _factory.Services.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var entries = await db.WaitlistEntries.AsNoTracking().Where(w => w.TicketTypeId == ticketTypeId).OrderBy(w => w.CreatedAt).ToListAsync();
        entries.Take(seats).Should().OnlyContain(w => w.Status == WaitlistStatus.Offered, "the first three in line get the seats");
        entries.Skip(seats).Should().OnlyContain(w => w.Status == WaitlistStatus.Waiting);
        entries.Select(w => w.OfferOrderId).Where(id => id != null).Should().OnlyHaveUniqueItems();

        var pendingOrders = await db.Orders.CountAsync(o => o.EventId == eventId && o.Status == OrderStatus.Pending);
        pendingOrders.Should().Be(seats);
        var ticketType = await db.TicketTypes.AsNoTracking().SingleAsync(t => t.Id == ticketTypeId);
        ticketType.Held.Should().Be(seats);
        ticketType.Available.Should().Be(0);
    }

    [Fact]
    public async Task Leave_RemovesMeFromTheLine()
    {
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 1);
        await HoldAllSeatsAsync(ticketTypeId, 1);
        var a = await _factory.CreateLoggedInClientAsync();
        var b = await _factory.CreateLoggedInClientAsync();
        (await JoinAsync(a, eventId, ticketTypeId, 1)).EnsureSuccessStatusCode();
        (await JoinAsync(b, eventId, ticketTypeId, 1)).EnsureSuccessStatusCode();

        var entryA = await MyWaitlistAsync(a);
        (await a.Client.DeleteAsync($"/api/me/waitlist/{entryA.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await MyWaitlistAsync(b)).Position.Should().Be(1);
        (await b.Client.DeleteAsync($"/api/me/waitlist/{entryA.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound, "not B's entry");
        (await JoinAsync(a, eventId, ticketTypeId, 1)).StatusCode.Should().Be(HttpStatusCode.Created, "A may join again after leaving");
    }

    // ------------------------------------------------------------------ helpers

    private static Task<HttpResponseMessage> JoinAsync(LoggedInClient client, Guid eventId, Guid ticketTypeId, int quantity) =>
        client.Client.PostAsJsonAsync($"/api/events/{eventId}/waitlist", new JoinWaitlistRequest(ticketTypeId, quantity));

    private static async Task<Guid> ReserveAsync(LoggedInClient client, Guid ticketTypeId, int quantity)
    {
        var response = await client.Client.PostAsJsonAsync("/api/orders", new { items = new[] { new { ticketTypeId, quantity } } });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    /// <summary>Sells out the ticket type by holding every seat for a throwaway buyer.</summary>
    private async Task HoldAllSeatsAsync(Guid ticketTypeId, int quantity) =>
        await ReserveAsync(await _factory.CreateLoggedInClientAsync(), ticketTypeId, quantity);

    private static async Task<WaitlistEntryDto> MyWaitlistAsync(LoggedInClient client)
    {
        var list = await client.Client.GetFromJsonAsync<List<WaitlistEntryDto>>("/api/me/waitlist", JsonOptions);
        return list!.Single();
    }

    private async Task<int> RunJobAsync(Guid ticketTypeId)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ProcessWaitlistJob>().RunAsync(ticketTypeId, CancellationToken.None);
    }

    private async Task<WaitlistEntry> LoadEntryAsync(Guid userId, Guid ticketTypeId)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().WaitlistEntries.AsNoTracking()
            .SingleAsync(w => w.UserId == userId && w.TicketTypeId == ticketTypeId);
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };
}
