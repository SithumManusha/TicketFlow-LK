using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Application.Abstractions;
using TicketFlow.Application.Bookings;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.IntegrationTests.Infrastructure;

namespace TicketFlow.IntegrationTests.Payments;

/// <summary>
/// POST /api/webhooks/stripe with properly signed fake Stripe events.
/// Checks payment, idempotency (duplicates), signature checks and the late-payment cases.
/// </summary>
[Collection(ApiCollection.Name)]
public class StripeWebhookTests
{
    private readonly TicketFlowApiFactory _factory;

    public StripeWebhookTests(TicketFlowApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Completed_MarksOrderPaid_AndMovesSeatsFromHeldToSold()
    {
        var flow = await StartCheckoutAsync(quantity: 3, capacity: 10);

        var response = await SendCompletedAsync(flow);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("processed");

        var order = await LoadOrderAsync(flow.OrderId);
        order.Status.Should().Be(OrderStatus.Paid);
        order.PaidAt.Should().NotBeNull();
        order.StripePaymentIntentId.Should().StartWith("pi_test_");

        var ticketType = await _factory.GetTicketTypeAsync(flow.TicketTypeId);
        ticketType.Sold.Should().Be(3);
        ticketType.Held.Should().Be(0);

        // One ticket per seat, each with a QR code our signer accepts.
        var tickets = await _factory.GetTicketsForOrderAsync(flow.OrderId);
        tickets.Should().HaveCount(3);
        tickets.Select(t => t.Code).Should().OnlyHaveUniqueItems();
        var signer = _factory.Services.GetRequiredService<IQrSigner>();
        foreach (var ticket in tickets)
        {
            signer.TryVerify(ticket.Code, out var verifiedId).Should().BeTrue();
            verifiedId.Should().Be(ticket.Id);
            ticket.UserId.Should().Be(flow.Buyer.UserId);
            ticket.Status.Should().Be(TicketStatus.Valid);
        }
    }

    [Fact]
    public async Task SameEventDeliveredTwice_IsProcessedOnce()
    {
        var flow = await StartCheckoutAsync(quantity: 2, capacity: 10);
        var body = CompletedBody(flow, eventId: $"evt_test_{Guid.NewGuid():N}");

        var first = await PostSignedAsync(body);
        var second = await PostSignedAsync(body);

        (await first.Content.ReadAsStringAsync()).Should().Contain("processed");
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        (await second.Content.ReadAsStringAsync()).Should().Contain("duplicate");

        (await _factory.GetTicketTypeAsync(flow.TicketTypeId)).Sold.Should().Be(2); // not 4
        (await CountPaymentEventsAsync(body)).Should().Be(1);
        (await _factory.GetTicketsForOrderAsync(flow.OrderId)).Should().HaveCount(2); // tickets issued once
    }

    [Fact]
    public async Task SameEventDelivered5TimesInParallel_IsProcessedOnce()
    {
        var flow = await StartCheckoutAsync(quantity: 2, capacity: 10);
        var body = CompletedBody(flow, eventId: $"evt_test_{Guid.NewGuid():N}");

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deliveries = Enumerable.Range(0, 5).Select(async _ =>
        {
            await gate.Task;
            return await PostSignedAsync(body);
        }).ToList();
        gate.SetResult();
        var responses = await Task.WhenAll(deliveries);

        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.OK);
        var statuses = await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync()));
        statuses.Count(s => s.Contains("processed")).Should().Be(1);
        statuses.Count(s => s.Contains("duplicate")).Should().Be(4);

        (await _factory.GetTicketTypeAsync(flow.TicketTypeId)).Sold.Should().Be(2);
        (await CountPaymentEventsAsync(body)).Should().Be(1);
        (await _factory.GetTicketsForOrderAsync(flow.OrderId)).Should().HaveCount(2);
    }

    [Fact]
    public async Task InvalidSignature_Is400_AndNothingChanges()
    {
        var flow = await StartCheckoutAsync(quantity: 1, capacity: 10);
        var body = CompletedBody(flow);

        var wrongSecret = await StripeWebhookSender.PostAsync(_factory.CreateClient(), body,
            StripeWebhookSender.Sign(body, "whsec_someone_else"));
        var tampered = await StripeWebhookSender.PostAsync(_factory.CreateClient(), body.Replace("\"paid\"", "\"paid\" "),
            StripeWebhookSender.Sign(body, _factory.WebhookSecret));
        var tooOld = await StripeWebhookSender.PostAsync(_factory.CreateClient(), body,
            StripeWebhookSender.Sign(body, _factory.WebhookSecret, DateTimeOffset.UtcNow.AddMinutes(-10)));
        var missing = await StripeWebhookSender.PostAsync(_factory.CreateClient(), body, "");

        new[] { wrongSecret, tampered, tooOld, missing }.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.BadRequest);
        (await LoadOrderAsync(flow.OrderId)).Status.Should().Be(OrderStatus.Pending);
        (await _factory.GetTicketTypeAsync(flow.TicketTypeId)).Sold.Should().Be(0);
        (await CountPaymentEventsAsync(body)).Should().Be(0);
        (await _factory.GetTicketsForOrderAsync(flow.OrderId)).Should().BeEmpty();
    }

    [Fact]
    public async Task AmountMismatch_IsNotFulfilled()
    {
        var flow = await StartCheckoutAsync(quantity: 2, capacity: 10, price: 2500m);

        // Stripe says 1.00 LKR was paid instead of 5,000.00.
        var body = StripeWebhookSender.CheckoutSessionEvent("checkout.session.completed", flow.OrderId, flow.SessionId, amountTotal: 100);
        var response = await PostSignedAsync(body);

        response.StatusCode.Should().Be(HttpStatusCode.OK); // never make Stripe retry a business problem
        (await LoadOrderAsync(flow.OrderId)).Status.Should().Be(OrderStatus.Pending);
        var ticketType = await _factory.GetTicketTypeAsync(flow.TicketTypeId);
        ticketType.Sold.Should().Be(0);
        ticketType.Held.Should().Be(2);
        (await _factory.GetTicketsForOrderAsync(flow.OrderId)).Should().BeEmpty();
    }

    [Fact]
    public async Task WrongCurrency_IsNotFulfilled()
    {
        var flow = await StartCheckoutAsync(quantity: 1, capacity: 10);

        var body = StripeWebhookSender.CheckoutSessionEvent("checkout.session.completed", flow.OrderId, flow.SessionId, flow.AmountMinor, currency: "usd");
        (await PostSignedAsync(body)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await LoadOrderAsync(flow.OrderId)).Status.Should().Be(OrderStatus.Pending);
    }

    [Fact]
    public async Task SessionExpired_CancelsOrder_AndReleasesSeats()
    {
        var flow = await StartCheckoutAsync(quantity: 3, capacity: 10);

        var body = StripeWebhookSender.CheckoutSessionEvent("checkout.session.expired", flow.OrderId, flow.SessionId, flow.AmountMinor, paymentStatus: "unpaid");
        var response = await PostSignedAsync(body);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await LoadOrderAsync(flow.OrderId)).Status.Should().Be(OrderStatus.Cancelled);
        var ticketType = await _factory.GetTicketTypeAsync(flow.TicketTypeId);
        ticketType.Held.Should().Be(0);
        ticketType.Available.Should().Be(10);
    }

    [Fact]
    public async Task LateCompletedAfterCancel_SeatsStillFree_OrderBecomesPaid()
    {
        var flow = await StartCheckoutAsync(quantity: 2, capacity: 10);
        (await flow.Buyer.Client.DeleteAsync($"/api/orders/{flow.OrderId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _factory.GetTicketTypeAsync(flow.TicketTypeId)).Held.Should().Be(0);

        var response = await SendCompletedAsync(flow);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await LoadOrderAsync(flow.OrderId)).Status.Should().Be(OrderStatus.Paid);
        var ticketType = await _factory.GetTicketTypeAsync(flow.TicketTypeId);
        ticketType.Sold.Should().Be(2);
        ticketType.Held.Should().Be(0);
        (await _factory.GetTicketsForOrderAsync(flow.OrderId)).Should().HaveCount(2);
    }

    [Fact]
    public async Task LateCompletedAfterCancel_SoldOut_IsRefunded()
    {
        // Buyer A reserves both seats, starts paying, then cancels.
        var flow = await StartCheckoutAsync(quantity: 2, capacity: 2);
        await flow.Buyer.Client.DeleteAsync($"/api/orders/{flow.OrderId}");

        // Buyer B takes both seats.
        var buyerB = await _factory.CreateLoggedInClientAsync();
        (await buyerB.Client.PostAsJsonAsync("/api/orders", new ReserveRequest(new[] { new ReserveItem(flow.TicketTypeId, 2) })))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // Buyer A's payment completes anyway (e.g. they paid in another tab).
        var paymentIntentId = $"pi_test_{Guid.NewGuid():N}";
        var body = StripeWebhookSender.CheckoutSessionEvent("checkout.session.completed", flow.OrderId, flow.SessionId, flow.AmountMinor, paymentIntentId: paymentIntentId);
        var response = await PostSignedAsync(body);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await LoadOrderAsync(flow.OrderId)).Status.Should().Be(OrderStatus.Refunded);
        _factory.Payments.Refunds.Should().Contain(r => r.PaymentIntentId == paymentIntentId);

        var ticketType = await _factory.GetTicketTypeAsync(flow.TicketTypeId);
        ticketType.Sold.Should().Be(0);
        ticketType.Held.Should().Be(2); // still buyer B's
        (await _factory.GetTicketsForOrderAsync(flow.OrderId)).Should().BeEmpty();
    }

    [Fact]
    public async Task UnknownEventType_IsIgnoredWith200()
    {
        var body = StripeWebhookSender.CheckoutSessionEvent("customer.created", Guid.NewGuid(), "cs_test_x", 100);

        var response = await PostSignedAsync(body);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("ignored");
    }

    // ------------------------------------------------------------------ helpers

    private sealed record CheckoutFlow(LoggedInClient Buyer, Guid OrderId, Guid TicketTypeId, string SessionId, long AmountMinor);

    /// <summary>Buyer reserves seats over HTTP and starts checkout (fake Stripe), like the real app.</summary>
    private async Task<CheckoutFlow> StartCheckoutAsync(int quantity, int capacity, decimal price = 1500m)
    {
        var (_, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity, price);
        var buyer = await _factory.CreateLoggedInClientAsync();

        var reserve = await buyer.Client.PostAsJsonAsync("/api/orders", new ReserveRequest(new[] { new ReserveItem(ticketTypeId, quantity) }));
        reserve.StatusCode.Should().Be(HttpStatusCode.Created);
        var order = await reserve.Content.ReadFromJsonAsync<OrderIdOnly>();

        var checkout = await (await buyer.Client.PostAsync($"/api/orders/{order!.Id}/checkout", null)).Content.ReadFromJsonAsync<CheckoutDto>();
        return new CheckoutFlow(buyer, order.Id, ticketTypeId, checkout!.SessionId, (long)(order.TotalLkr * 100));
    }

    private static string CompletedBody(CheckoutFlow flow, string? eventId = null) =>
        StripeWebhookSender.CheckoutSessionEvent("checkout.session.completed", flow.OrderId, flow.SessionId, flow.AmountMinor, eventId: eventId);

    private Task<HttpResponseMessage> SendCompletedAsync(CheckoutFlow flow) => PostSignedAsync(CompletedBody(flow));

    private Task<HttpResponseMessage> PostSignedAsync(string body) =>
        StripeWebhookSender.PostAsync(_factory.CreateClient(), body, StripeWebhookSender.Sign(body, _factory.WebhookSecret));

    private async Task<Order> LoadOrderAsync(Guid orderId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Orders.AsNoTracking().SingleAsync(o => o.Id == orderId);
    }

    private async Task<int> CountPaymentEventsAsync(string body)
    {
        var eventId = System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("id").GetString();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.PaymentEvents.CountAsync(e => e.StripeEventId == eventId);
    }

    private sealed record OrderIdOnly(Guid Id, decimal TotalLkr);
}
