using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using TicketFlow.Application.Bookings;
using TicketFlow.IntegrationTests.Infrastructure;

namespace TicketFlow.IntegrationTests.Tickets;

/// <summary>
/// GET /api/me/tickets, /api/me/tickets/{id}/qr and /api/me/orders after a full
/// reserve -> checkout -> (signed) webhook flow.
/// </summary>
[Collection(ApiCollection.Name)]
public class MyTicketsTests
{
    // Every PNG file starts with these 8 bytes.
    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    private readonly TicketFlowApiFactory _factory;

    public MyTicketsTests(TicketFlowApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task AfterPayment_MyTicketsListsOnePerSeat_AndQrIsAPng()
    {
        var (buyer, orderId) = await BuyAndPayAsync(quantity: 2);

        var tickets = (await buyer.Client.GetFromJsonAsync<List<TicketForTest>>("/api/me/tickets"))!;

        tickets.Should().HaveCount(2);
        tickets.Should().OnlyContain(t => t.OrderId == orderId && t.Status == "Valid" && t.TicketTypeName == "General"
            && t.Venue == "Test Venue" && t.EventTitle.StartsWith("Test Event"));

        var qr = await buyer.Client.GetAsync($"/api/me/tickets/{tickets[0].Id}/qr");

        qr.StatusCode.Should().Be(HttpStatusCode.OK);
        qr.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        qr.Headers.CacheControl!.NoStore.Should().BeTrue();
        var bytes = await qr.Content.ReadAsByteArrayAsync();
        bytes.Take(8).Should().Equal(PngSignature);
        bytes.Length.Should().BeGreaterThan(200);
    }

    [Fact]
    public async Task SomeoneElsesTicketQr_Is404()
    {
        var (owner, _) = await BuyAndPayAsync(quantity: 1);
        var ticketId = (await owner.Client.GetFromJsonAsync<List<TicketForTest>>("/api/me/tickets"))![0].Id;
        var stranger = await _factory.CreateLoggedInClientAsync();

        var response = await stranger.Client.GetAsync($"/api/me/tickets/{ticketId}/qr");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.Client.GetFromJsonAsync<List<TicketForTest>>("/api/me/tickets")).Should().BeEmpty();
    }

    [Fact]
    public async Task MyOrders_ShowsThePaidOrder()
    {
        var (buyer, orderId) = await BuyAndPayAsync(quantity: 1);

        var orders = await buyer.Client.GetFromJsonAsync<List<OrderForTest>>("/api/me/orders");

        orders.Should().ContainSingle(o => o.Id == orderId && o.Status == "Paid");
    }

    [Fact]
    public async Task MyTickets_WithoutToken_Is401()
    {
        var response = await _factory.CreateClient().GetAsync("/api/me/tickets");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Reserve over HTTP, start checkout (fake Stripe), then deliver a signed "paid" webhook.</summary>
    private async Task<(LoggedInClient Buyer, Guid OrderId)> BuyAndPayAsync(int quantity)
    {
        var (_, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10, priceLkr: 1500m);
        var buyer = await _factory.CreateLoggedInClientAsync();

        var reserve = await buyer.Client.PostAsJsonAsync("/api/orders", new ReserveRequest(new[] { new ReserveItem(ticketTypeId, quantity) }));
        var order = await reserve.Content.ReadFromJsonAsync<OrderForTest>();
        var checkout = await (await buyer.Client.PostAsync($"/api/orders/{order!.Id}/checkout", null)).Content.ReadFromJsonAsync<CheckoutDto>();

        var body = StripeWebhookSender.CheckoutSessionEvent("checkout.session.completed", order.Id, checkout!.SessionId, (long)(order.TotalLkr * 100));
        var webhook = await StripeWebhookSender.PostAsync(_factory.CreateClient(), body, StripeWebhookSender.Sign(body, _factory.WebhookSecret));
        webhook.StatusCode.Should().Be(HttpStatusCode.OK);

        return (buyer, order.Id);
    }

    private sealed record TicketForTest(Guid Id, Guid OrderId, string EventTitle, string Venue, string TicketTypeName, string Status);

    private sealed record OrderForTest(Guid Id, string Status, decimal TotalLkr);
}
