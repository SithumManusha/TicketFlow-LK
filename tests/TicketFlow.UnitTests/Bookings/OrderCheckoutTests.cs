using FluentAssertions;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Exceptions;

namespace TicketFlow.UnitTests.Bookings;

/// <summary>Rules for starting a Stripe checkout on an order.</summary>
public class OrderCheckoutTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private static Order NewPendingOrder() =>
        Order.CreatePending(Guid.NewGuid(), Guid.NewGuid(), new[] { (Guid.NewGuid(), 2, 2500m) }, Now);

    [Fact]
    public void StartCheckout_StoresSession_AndExtendsHold()
    {
        var order = NewPendingOrder();
        var sessionExpiry = Now.AddMinutes(35);

        order.StartCheckout("cs_test_1", "https://pay/1", sessionExpiry, Now);

        order.StripeSessionId.Should().Be("cs_test_1");
        order.CheckoutUrl.Should().Be("https://pay/1");
        order.ExpiresAt.Should().Be(sessionExpiry);
        order.HasOpenCheckout(Now.AddMinutes(20)).Should().BeTrue();
        order.HasOpenCheckout(Now.AddMinutes(36)).Should().BeFalse();
    }

    [Fact]
    public void StartCheckout_NeverShortensHold()
    {
        var order = NewPendingOrder(); // hold ends Now + 10 min

        order.StartCheckout("cs_test_1", "https://pay/1", Now.AddMinutes(5), Now);

        order.ExpiresAt.Should().Be(Now.AddMinutes(10));
    }

    [Fact]
    public void StartCheckout_WhenHoldExpired_Throws()
    {
        var order = NewPendingOrder();

        var act = () => order.StartCheckout("cs_test_1", "https://pay/1", Now.AddMinutes(45), Now.AddMinutes(11));

        act.Should().Throw<InvalidStateException>().WithMessage("*expired*");
    }

    [Fact]
    public void StartCheckout_WhenCancelled_Throws()
    {
        var order = NewPendingOrder();
        order.Cancel(Now);

        var act = () => order.StartCheckout("cs_test_1", "https://pay/1", Now.AddMinutes(35), Now);

        act.Should().Throw<InvalidStateException>();
    }

    [Fact]
    public void HasOpenCheckout_FalseBeforeCheckoutStarts()
    {
        NewPendingOrder().HasOpenCheckout(Now).Should().BeFalse();
    }
}
