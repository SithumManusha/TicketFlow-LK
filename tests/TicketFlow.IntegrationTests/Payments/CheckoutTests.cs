using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Application.Bookings;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.IntegrationTests.Infrastructure;

namespace TicketFlow.IntegrationTests.Payments;

/// <summary>
/// POST /api/orders/{id}/checkout with the fake payment gateway (no real Stripe).
/// </summary>
[Collection(ApiCollection.Name)]
public class CheckoutTests
{
    private readonly TicketFlowApiFactory _factory;

    public CheckoutTests(TicketFlowApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Checkout_ReturnsUrl_AndExtendsHoldToSessionExpiry()
    {
        var (buyer, order) = await ReserveAsync(quantity: 2, price: 2500m);
        order.ExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddMinutes(10), TimeSpan.FromMinutes(1));

        var response = await buyer.Client.PostAsync($"/api/orders/{order.Id}/checkout", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var checkout = await response.Content.ReadFromJsonAsync<CheckoutDto>();
        checkout!.CheckoutUrl.Should().StartWith("https://checkout.stripe.test/pay/cs_test_");
        checkout.ExpiresAt.Should().BeAfter(DateTime.UtcNow.AddMinutes(30)); // Stripe minimum

        // The hold in the database now ends together with the Stripe session.
        var stored = await LoadOrderAsync(order.Id);
        stored.StripeSessionId.Should().Be(checkout.SessionId);
        stored.ExpiresAt.Should().BeCloseTo(checkout.ExpiresAt, TimeSpan.FromMilliseconds(1));

        // The gateway was given OUR prices and the buyer's email.
        var created = _factory.Payments.CreatedSessions.Single(s => s.OrderId == order.Id);
        created.Lines.Should().ContainSingle(l => l.Quantity == 2 && l.UnitPriceLkr == 2500m);
        created.Email.Should().Be(buyer.Email);
    }

    [Fact]
    public async Task Checkout_CalledTwice_ReturnsSameSession()
    {
        var (buyer, order) = await ReserveAsync(quantity: 1);

        var first = await (await buyer.Client.PostAsync($"/api/orders/{order.Id}/checkout", null)).Content.ReadFromJsonAsync<CheckoutDto>();
        var second = await (await buyer.Client.PostAsync($"/api/orders/{order.Id}/checkout", null)).Content.ReadFromJsonAsync<CheckoutDto>();

        second!.SessionId.Should().Be(first!.SessionId);
        second.CheckoutUrl.Should().Be(first.CheckoutUrl);
        _factory.Payments.CreatedSessions.Count(s => s.OrderId == order.Id).Should().Be(1);
    }

    [Fact]
    public async Task Checkout_SomeoneElsesOrder_Is404()
    {
        var (_, order) = await ReserveAsync(quantity: 1);
        var stranger = await _factory.CreateLoggedInClientAsync();

        var response = await stranger.Client.PostAsync($"/api/orders/{order.Id}/checkout", null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Cancel_ExpiresStripeSession_AndCheckoutAfterCancelIs409()
    {
        var (buyer, order) = await ReserveAsync(quantity: 1);
        var checkout = await (await buyer.Client.PostAsync($"/api/orders/{order.Id}/checkout", null)).Content.ReadFromJsonAsync<CheckoutDto>();

        var cancel = await buyer.Client.DeleteAsync($"/api/orders/{order.Id}");

        cancel.StatusCode.Should().Be(HttpStatusCode.NoContent);
        _factory.Payments.ExpiredSessions.Should().Contain(checkout!.SessionId);

        var again = await buyer.Client.PostAsync($"/api/orders/{order.Id}/checkout", null);
        again.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Checkout_WhenPaymentsNotConfigured_Is503()
    {
        var (buyer, order) = await ReserveAsync(quantity: 1);
        _factory.Payments.IsConfigured = false;
        try
        {
            var response = await buyer.Client.PostAsync($"/api/orders/{order.Id}/checkout", null);

            response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            (await response.Content.ReadAsStringAsync()).Should().Contain("Payments are not configured");
        }
        finally
        {
            _factory.Payments.IsConfigured = true;
        }
    }

    // ------------------------------------------------------------------ helpers

    private async Task<(LoggedInClient Buyer, OrderDto Order)> ReserveAsync(int quantity, decimal price = 1500m)
    {
        var (_, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 20, priceLkr: price);
        var buyer = await _factory.CreateLoggedInClientAsync();

        var response = await buyer.Client.PostAsJsonAsync("/api/orders", new ReserveRequest(new[] { new ReserveItem(ticketTypeId, quantity) }));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var order = await response.Content.ReadFromJsonAsync<OrderDtoForTest>();
        return (buyer, new OrderDto(order!.Id, Guid.Empty, "", default, order.TotalLkr, DateTime.UtcNow, order.ExpiresAt, Array.Empty<OrderItemDto>()));
    }

    private async Task<TicketFlow.Domain.Entities.Order> LoadOrderAsync(Guid orderId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Orders.AsNoTracking().SingleAsync(o => o.Id == orderId);
    }

    /// <summary>Enums come back as text in JSON, so read only the fields we need.</summary>
    private sealed record OrderDtoForTest(Guid Id, decimal TotalLkr, DateTime ExpiresAt);
}
