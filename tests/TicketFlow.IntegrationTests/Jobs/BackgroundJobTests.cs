using System.Net;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Application.Bookings;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Jobs;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.IntegrationTests.Infrastructure;

namespace TicketFlow.IntegrationTests.Jobs;

/// <summary>
/// The Day 20 background jobs, run directly (Hangfire is switched off in tests),
/// plus the "one pending order per user and event" database index.
/// </summary>
[Collection(ApiCollection.Name)]
public class BackgroundJobTests
{
    private readonly TicketFlowApiFactory _factory;

    public BackgroundJobTests(TicketFlowApiFactory factory)
    {
        _factory = factory;
    }

    // ------------------------------------------------------------------ hold expiry

    [Fact]
    public async Task ReleaseExpiredHolds_ReleasesSeats_AndIsSafeToRunTwiceAndConcurrently()
    {
        var (_, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10);
        var orderA = await ReserveAsync(ticketTypeId, 3);
        var orderB = await ReserveAsync(ticketTypeId, 2);
        var stillValid = await ReserveAsync(ticketTypeId, 1);
        (await _factory.GetTicketTypeAsync(ticketTypeId)).Held.Should().Be(6);

        await SetExpiresAtAsync(DateTime.UtcNow.AddMinutes(-1), orderA, orderB);

        // Two job runs at the same moment (like two servers), then a third one later.
        var parallel = await Task.WhenAll(RunExpiryJobAsync(), RunExpiryJobAsync());
        var again = await RunExpiryJobAsync();

        (parallel.Sum() + again).Should().BeGreaterThanOrEqualTo(2); // other tests may leave expired orders too
        var ticketType = await _factory.GetTicketTypeAsync(ticketTypeId);
        ticketType.Held.Should().Be(1); // only the still-valid order keeps its seat
        ticketType.Available.Should().Be(9);

        (await StatusOfAsync(orderA)).Should().Be(OrderStatus.Expired);
        (await StatusOfAsync(orderB)).Should().Be(OrderStatus.Expired);
        (await StatusOfAsync(stillValid)).Should().Be(OrderStatus.Pending);
    }

    [Fact]
    public async Task ReleaseExpiredHolds_ExpiresTheStripeSessionToo()
    {
        var (_, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10);
        var buyer = await _factory.CreateLoggedInClientAsync();
        var order = await (await buyer.Client.PostAsJsonAsync("/api/orders", new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 1) })))
            .Content.ReadFromJsonAsync<IdOnly>();
        var checkout = await (await buyer.Client.PostAsync($"/api/orders/{order!.Id}/checkout", null)).Content.ReadFromJsonAsync<CheckoutDto>();

        await SetExpiresAtAsync(DateTime.UtcNow.AddMinutes(-1), order.Id);
        await RunExpiryJobAsync();

        _factory.Payments.ExpiredSessions.Should().Contain(checkout!.SessionId);
    }

    // ------------------------------------------------------------------ tickets email

    [Fact]
    public async Task Payment_QueuesTicketEmail_AfterCommit()
    {
        var (_, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10, priceLkr: 1500m);
        var buyer = await _factory.CreateLoggedInClientAsync();
        var order = await (await buyer.Client.PostAsJsonAsync("/api/orders", new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 2) })))
            .Content.ReadFromJsonAsync<IdOnly>();
        var checkout = await (await buyer.Client.PostAsync($"/api/orders/{order!.Id}/checkout", null)).Content.ReadFromJsonAsync<CheckoutDto>();

        var body = StripeWebhookSender.CheckoutSessionEvent("checkout.session.completed", order.Id, checkout!.SessionId, 300000);
        (await StripeWebhookSender.PostAsync(_factory.CreateClient(), body, StripeWebhookSender.Sign(body, _factory.WebhookSecret)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        _factory.Jobs.TicketEmailsQueued.Should().Contain(order.Id);
    }

    [Fact]
    public async Task TicketEmailJob_SendsOnce_WithPdfAttachment_EvenWhenRunTwiceAndConcurrently()
    {
        var organizerId = await _factory.CreateUserAsync();
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventForAsync(organizerId, capacity: 10);
        var buyerEmail = $"pdf-{Guid.NewGuid():N}@test.lk";
        var buyerId = await CreateUserWithEmailAsync(buyerEmail);
        var tickets = await _factory.IssuePaidTicketsAsync(eventId, ticketTypeId, buyerId, count: 3);
        var orderId = tickets[0].OrderId;

        var results = await Task.WhenAll(RunTicketEmailJobAsync(orderId), RunTicketEmailJobAsync(orderId));
        var later = await RunTicketEmailJobAsync(orderId);

        results.Count(sent => sent).Should().Be(1);
        later.Should().BeFalse();

        var email = _factory.Emails.To(buyerEmail).Should().ContainSingle().Subject;
        email.Subject.Should().StartWith("Your tickets:");
        var pdf = email.Attachments.Should().ContainSingle().Subject;
        pdf.ContentType.Should().Be("application/pdf");
        Encoding.ASCII.GetString(pdf.Content, 0, 5).Should().Be("%PDF-");
        pdf.Content.Length.Should().BeGreaterThan(5_000); // 3 pages with QR images

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Orders.SingleAsync(o => o.Id == orderId)).TicketsEmailedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task MissingTicketEmailsJob_QueuesPaidOrdersWithoutEmail()
    {
        var organizerId = await _factory.CreateUserAsync();
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventForAsync(organizerId, capacity: 10);
        var tickets = await _factory.IssuePaidTicketsAsync(eventId, ticketTypeId, await _factory.CreateUserAsync(), count: 1);
        var orderId = tickets[0].OrderId;

        // Pretend it was paid 10 minutes ago and the email was never queued (crash right after commit).
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Orders.Where(o => o.Id == orderId).ExecuteUpdateAsync(s => s.SetProperty(o => o.PaidAt, DateTime.UtcNow.AddMinutes(-10)));
        }

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<SendMissingTicketEmailsJob>().RunAsync(CancellationToken.None);
        }

        _factory.Jobs.TicketEmailsQueued.Should().Contain(orderId);
    }

    // ------------------------------------------------------------------ reminders

    [Fact]
    public async Task ReminderJob_SendsOncePerOrder_OnlyForEventsTomorrow()
    {
        var organizerId = await _factory.CreateUserAsync();
        var (tomorrowEvent, tomorrowTicketType) = await _factory.CreatePublishedEventForAsync(organizerId, capacity: 10, startsAt: DateTime.UtcNow.AddHours(24));
        var (laterEvent, laterTicketType) = await _factory.CreatePublishedEventForAsync(organizerId, capacity: 10, startsAt: DateTime.UtcNow.AddDays(3));

        var tomorrowBuyer = $"remind-{Guid.NewGuid():N}@test.lk";
        var laterBuyer = $"later-{Guid.NewGuid():N}@test.lk";
        await _factory.IssuePaidTicketsAsync(tomorrowEvent, tomorrowTicketType, await CreateUserWithEmailAsync(tomorrowBuyer), count: 1);
        await _factory.IssuePaidTicketsAsync(laterEvent, laterTicketType, await CreateUserWithEmailAsync(laterBuyer), count: 1);

        await Task.WhenAll(RunReminderJobAsync(), RunReminderJobAsync());
        await RunReminderJobAsync();

        _factory.Emails.To(tomorrowBuyer).Should().ContainSingle(e => e.Subject.StartsWith("Tomorrow:"));
        _factory.Emails.To(laterBuyer).Should().BeEmpty();
    }

    // ------------------------------------------------------------------ pending-order index

    [Fact]
    public async Task SameUser_TwoOrdersAtTheSameMoment_One201AndOne409()
    {
        var (_, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 50);
        var buyer = await _factory.CreateLoggedInClientAsync();
        var body = new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 1) });

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = Enumerable.Range(0, 2).Select(async _ =>
        {
            await gate.Task;
            return await buyer.Client.PostAsJsonAsync("/api/orders", body);
        }).ToList();
        gate.SetResult();
        var responses = await Task.WhenAll(requests);

        responses.Select(r => r.StatusCode).Should().BeEquivalentTo(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict });
        (await _factory.GetTicketTypeAsync(ticketTypeId)).Held.Should().Be(1);
    }

    [Fact]
    public async Task ExpiredButNotYetCleanedHold_DoesNotBlockANewOrder()
    {
        var (_, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10);
        var buyer = await _factory.CreateLoggedInClientAsync();
        var first = await (await buyer.Client.PostAsJsonAsync("/api/orders", new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 4) })))
            .Content.ReadFromJsonAsync<IdOnly>();
        await SetExpiresAtAsync(DateTime.UtcNow.AddMinutes(-1), first!.Id); // hold ran out; job hasn't run yet

        var second = await buyer.Client.PostAsJsonAsync("/api/orders", new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 2) }));

        second.StatusCode.Should().Be(HttpStatusCode.Created);
        (await StatusOfAsync(first.Id)).Should().Be(OrderStatus.Expired);
        (await _factory.GetTicketTypeAsync(ticketTypeId)).Held.Should().Be(2); // old 4 released, new 2 held
    }

    // ------------------------------------------------------------------ helpers

    private async Task<Guid> ReserveAsync(Guid ticketTypeId, int quantity)
    {
        var buyer = await _factory.CreateUserAsync();
        using var scope = _factory.Services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<IBookingService>()
            .ReserveAsync(buyer, new ReserveRequest(new[] { new ReserveItem(ticketTypeId, quantity) }));
        result.Succeeded.Should().BeTrue();
        return result.Value!.Id;
    }

    private async Task SetExpiresAtAsync(DateTime expiresAt, params Guid[] orderIds)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Orders.Where(o => orderIds.Contains(o.Id)).ExecuteUpdateAsync(s => s.SetProperty(o => o.ExpiresAt, expiresAt));
    }

    private async Task<OrderStatus> StatusOfAsync(Guid orderId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Orders.Where(o => o.Id == orderId).Select(o => o.Status).SingleAsync();
    }

    private async Task<Guid> CreateUserWithEmailAsync(string email)
    {
        var id = await _factory.CreateUserAsync();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Id == id);
        user.Email = email;
        user.NormalizedEmail = email.ToUpperInvariant();
        await db.SaveChangesAsync();
        return id;
    }

    // Each job run gets its own DI scope, exactly like Hangfire does.
    private async Task<int> RunExpiryJobAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ReleaseExpiredHoldsJob>().RunAsync(CancellationToken.None);
    }

    private async Task<bool> RunTicketEmailJobAsync(Guid orderId)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<SendTicketEmailJob>().RunAsync(orderId, CancellationToken.None);
    }

    private async Task<int> RunReminderJobAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<EventReminderJob>().RunAsync(CancellationToken.None);
    }

    private sealed record IdOnly(Guid Id);
}
