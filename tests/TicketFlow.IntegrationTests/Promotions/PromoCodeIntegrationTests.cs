using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Application.Bookings;
using TicketFlow.Application.Common;
using TicketFlow.Application.Promotions;
using TicketFlow.Domain.Constants;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Jobs;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.IntegrationTests.Infrastructure;

namespace TicketFlow.IntegrationTests.Promotions;

/// <summary>
/// Promo codes against the real database: limited uses under parallel load,
/// 400 for bad codes, uses coming back on cancel/expiry, and Stripe amounts.
/// </summary>
[Collection(ApiCollection.Name)]
public class PromoCodeIntegrationTests
{
    private readonly TicketFlowApiFactory _factory;

    public PromoCodeIntegrationTests(TicketFlowApiFactory factory) => _factory = factory;

    // ------------------------------------------------------------------ limited uses

    [Fact]
    public async Task TwentyParallelReserves_MaxUsesFive_ExactlyFiveDiscounted()
    {
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 100, priceLkr: 2000m);
        var promo = await AddPromoAsync(eventId, "LIMITED5", percentOff: 25, maxUses: 5);
        var buyers = await _factory.CreateUsersAsync(20);

        var results = await ReserveInParallelAsync(buyers, new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 1) }, "limited5"));

        var discounted = results.Where(r => r.Succeeded && r.Value!.DiscountLkr > 0).ToList();
        discounted.Should().HaveCount(5);
        discounted.Should().OnlyContain(r => r.Value!.TotalLkr == 1500m && r.Value.SubtotalLkr == 2000m && r.Value.PromoCode == "LIMITED5");
        results.Where(r => !r.Succeeded).Should().OnlyContain(r => r.ErrorType == ErrorType.Conflict);
        results.Where(r => r.Succeeded).Should().HaveCount(5, "an order with a used-up code is refused, not silently charged full price");

        (await GetPromoAsync(promo.Id)).UsedCount.Should().Be(5);
        (await _factory.GetTicketTypeAsync(ticketTypeId)).Held.Should().Be(5);
    }

    // ------------------------------------------------------------------ invalid codes -> 400

    [Theory]
    [InlineData("expired")]
    [InlineData("inactive")]
    [InlineData("unknown")]
    [InlineData("notyet")]
    public async Task Reserve_WithUnusableCode_Returns400_AndHoldsNothing(string kind)
    {
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10);
        var now = DateTime.UtcNow;
        var code = kind switch
        {
            "expired" => (await AddPromoAsync(eventId, "OLD", 10, validTo: now.AddMinutes(-5))).Code,
            "inactive" => (await AddPromoAsync(eventId, "OFF", 10, isActive: false)).Code,
            "notyet" => (await AddPromoAsync(eventId, "SOON", 10, validFrom: now.AddDays(1))).Code,
            _ => "NOSUCHCODE"
        };
        var buyer = await _factory.CreateLoggedInClientAsync();

        var response = await buyer.Client.PostAsJsonAsync("/api/orders",
            new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 2) }, code));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("errors").TryGetProperty("PromoCode", out _).Should().BeTrue();
        (await _factory.GetTicketTypeAsync(ticketTypeId)).Held.Should().Be(0);
        (await _factory.CountOrdersAsync(eventId)).Should().Be(0);
    }

    [Fact]
    public async Task CodeFromAnotherEvent_IsNotValid()
    {
        var (otherEvent, _) = await _factory.CreatePublishedEventAsync(capacity: 10);
        await AddPromoAsync(otherEvent, "ELSEWHERE", 50);
        var (_, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10);
        var buyer = await _factory.CreateUserAsync();

        var result = await ReserveAsync(buyer, new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 1) }, "ELSEWHERE"));

        result.ErrorType.Should().Be(ErrorType.Validation);
    }

    // ------------------------------------------------------------------ uses come back

    [Fact]
    public async Task Cancel_ReleasesTheUse_SoTheNextBuyerCanUseIt()
    {
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10);
        var promo = await AddPromoAsync(eventId, "ONEONLY", percentOff: 50, maxUses: 1);
        var (first, second) = (await _factory.CreateUserAsync(), await _factory.CreateUserAsync());
        var request = new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 1) }, "OneOnly");

        var firstOrder = await ReserveAsync(first, request);
        firstOrder.Succeeded.Should().BeTrue();
        (await ReserveAsync(second, request)).ErrorType.Should().Be(ErrorType.Conflict); // used up

        using (var scope = _factory.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<IBookingService>().CancelAsync(first, firstOrder.Value!.Id)).Succeeded.Should().BeTrue();
        }
        (await GetPromoAsync(promo.Id)).UsedCount.Should().Be(0);

        var secondTry = await ReserveAsync(second, request);
        secondTry.Succeeded.Should().BeTrue();
        secondTry.Value!.DiscountLkr.Should().Be(750m);
    }

    [Fact]
    public async Task ExpiredHold_ReleasesTheUse()
    {
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10);
        var promo = await AddPromoAsync(eventId, "EXPIRYTEST", amountOffLkr: 200m, maxUses: 3);
        var buyer = await _factory.CreateUserAsync();
        var order = await ReserveAsync(buyer, new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 1) }, "EXPIRYTEST"));
        (await GetPromoAsync(promo.Id)).UsedCount.Should().Be(1);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Orders.Where(o => o.Id == order.Value!.Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)));
            await scope.ServiceProvider.GetRequiredService<ReleaseExpiredHoldsJob>().RunAsync(CancellationToken.None);
        }

        (await GetPromoAsync(promo.Id)).UsedCount.Should().Be(0);
    }

    // ------------------------------------------------------------------ Stripe amounts

    [Fact]
    public async Task Checkout_SendsDiscountedTotal_AndWebhookAcceptsOnlyThatAmount()
    {
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10, priceLkr: 1500m);
        await AddPromoAsync(eventId, "TWENTY", percentOff: 20);
        var buyer = await _factory.CreateLoggedInClientAsync();

        var reserve = await buyer.Client.PostAsJsonAsync("/api/orders", new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 2) }, "twenty"));
        reserve.StatusCode.Should().Be(HttpStatusCode.Created);
        var order = (await reserve.Content.ReadFromJsonAsync<JsonElement>());
        var orderId = order.GetProperty("id").GetGuid();
        order.GetProperty("subtotalLkr").GetDecimal().Should().Be(3000m);
        order.GetProperty("discountLkr").GetDecimal().Should().Be(600m);
        order.GetProperty("totalLkr").GetDecimal().Should().Be(2400m);

        (await buyer.Client.PostAsync($"/api/orders/{orderId}/checkout", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var session = _factory.Payments.CreatedSessions.Single(s => s.OrderId == orderId);
        session.Lines.Sum(l => l.Quantity * l.UnitPriceLkr).Should().Be(2400m, "Stripe's amount_total must equal the discounted order total");

        // Stripe reporting the FULL price is a mismatch -> not fulfilled.
        await PostCompletedAsync(orderId, session.SessionId, amountMinor: 300000);
        (await LoadOrderAsync(orderId)).Status.Should().Be(OrderStatus.Pending);

        // The discounted amount -> paid, 2 tickets.
        await PostCompletedAsync(orderId, session.SessionId, amountMinor: 240000);
        (await LoadOrderAsync(orderId)).Status.Should().Be(OrderStatus.Paid);
        (await _factory.GetTicketsForOrderAsync(orderId)).Should().HaveCount(2);
    }

    [Fact]
    public async Task HundredPercentCode_ConfirmsWithoutStripe_AndIssuesTickets()
    {
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10);
        await AddPromoAsync(eventId, "GUESTLIST", percentOff: 100);
        var buyer = await _factory.CreateLoggedInClientAsync();

        var reserve = await buyer.Client.PostAsJsonAsync("/api/orders", new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 2) }, "GUESTLIST"));
        var orderId = (await reserve.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var checkout = await buyer.Client.PostAsync($"/api/orders/{orderId}/checkout", null);

        checkout.StatusCode.Should().Be(HttpStatusCode.OK);
        (await checkout.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("checkoutUrl").GetString().Should().StartWith("/checkout/success");
        _factory.Payments.CreatedSessions.Should().NotContain(s => s.OrderId == orderId);
        (await LoadOrderAsync(orderId)).Status.Should().Be(OrderStatus.Paid);
        (await _factory.GetTicketsForOrderAsync(orderId)).Should().HaveCount(2);
        var row = await _factory.GetTicketTypeAsync(ticketTypeId);
        (row.Sold, row.Held).Should().Be((2, 0));
    }

    // ------------------------------------------------------------------ organizer CRUD

    [Fact]
    public async Task Organizer_Crud_CaseInsensitiveUnique_AndOtherOrganizerGets404()
    {
        var organizer = await _factory.CreateLoggedInClientAsync(Roles.Organizer);
        var (eventId, _) = await _factory.CreatePublishedEventForAsync(organizer.UserId, capacity: 10);
        var url = $"/api/organizer/events/{eventId}/promo-codes";

        var created = await organizer.Client.PostAsJsonAsync(url, new PromoCodeRequest("Vesak25", 25, null, 100, null, null));
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var dto = await created.Content.ReadFromJsonAsync<PromoCodeDto>();
        dto!.Code.Should().Be("VESAK25");

        (await organizer.Client.PostAsJsonAsync(url, new PromoCodeRequest("vesak25", 10, null, null, null, null)))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await organizer.Client.PostAsJsonAsync(url, new PromoCodeRequest("BOTH", 10, 100m, null, null, null)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var updated = await organizer.Client.PutAsJsonAsync($"{url}/{dto.Id}", new PromoCodeRequest("ignored", null, 300m, null, null, null, IsActive: false));
        updated.StatusCode.Should().Be(HttpStatusCode.OK);
        var after = await updated.Content.ReadFromJsonAsync<PromoCodeDto>();
        (after!.Code, after.PercentOff, after.AmountOffLkr, after.IsActive).Should().Be(("VESAK25", null, 300m, false));

        var list = await organizer.Client.GetFromJsonAsync<List<PromoCodeDto>>(url);
        list.Should().ContainSingle(p => p.Id == dto.Id);

        var stranger = await _factory.CreateLoggedInClientAsync(Roles.Organizer);
        (await stranger.Client.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.Client.DeleteAsync($"{url}/{dto.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await organizer.Client.DeleteAsync($"{url}/{dto.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task UsedCode_CannotBeDeleted()
    {
        var organizer = await _factory.CreateLoggedInClientAsync(Roles.Organizer);
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventForAsync(organizer.UserId, capacity: 10);
        var promo = await AddPromoAsync(eventId, "KEEPME", 10);
        (await ReserveAsync(await _factory.CreateUserAsync(), new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 1) }, "KEEPME"))).Succeeded.Should().BeTrue();

        var response = await organizer.Client.DeleteAsync($"/api/organizer/events/{eventId}/promo-codes/{promo.Id}");

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    // ------------------------------------------------------------------ helpers

    private async Task<PromoCode> AddPromoAsync(Guid eventId, string code, int? percentOff = null, decimal? amountOffLkr = null,
        int? maxUses = null, DateTime? validFrom = null, DateTime? validTo = null, bool isActive = true)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var promo = PromoCode.Create(eventId, code, percentOff, amountOffLkr, maxUses, validFrom, validTo, isActive, DateTime.UtcNow);
        db.PromoCodes.Add(promo);
        await db.SaveChangesAsync();
        return promo;
    }

    private async Task<PromoCode> GetPromoAsync(Guid id)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().PromoCodes.AsNoTracking().SingleAsync(p => p.Id == id);
    }

    private async Task<Order> LoadOrderAsync(Guid id)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Orders.AsNoTracking().SingleAsync(o => o.Id == id);
    }

    private async Task<Result<OrderDto>> ReserveAsync(Guid userId, ReserveRequest request)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IBookingService>().ReserveAsync(userId, request);
    }

    private async Task<Result<OrderDto>[]> ReserveInParallelAsync(IEnumerable<Guid> buyers, ReserveRequest request)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = buyers.Select(userId => Task.Run(async () =>
        {
            using var scope = _factory.Services.CreateScope();
            var bookings = scope.ServiceProvider.GetRequiredService<IBookingService>();
            await gate.Task;
            return await bookings.ReserveAsync(userId, request);
        })).ToList();

        await Task.Delay(100); // let every task reach the gate
        gate.SetResult();      // GO!
        return await Task.WhenAll(tasks);
    }

    private async Task PostCompletedAsync(Guid orderId, string sessionId, long amountMinor)
    {
        var body = StripeWebhookSender.CheckoutSessionEvent("checkout.session.completed", orderId, sessionId, amountMinor);
        var response = await StripeWebhookSender.PostAsync(_factory.CreateClient(), body, StripeWebhookSender.Sign(body, _factory.WebhookSecret));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
