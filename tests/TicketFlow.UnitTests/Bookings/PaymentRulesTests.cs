using FluentAssertions;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Domain.Exceptions;

namespace TicketFlow.UnitTests.Bookings;

/// <summary>Payment-related rules: MarkPaid, MarkRefunded and TicketType.ConfirmSale.</summary>
public class PaymentRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private static Order NewPendingOrder() =>
        Order.CreatePending(Guid.NewGuid(), Guid.NewGuid(), new[] { (Guid.NewGuid(), 2, 2500m) }, Now);

    private static TicketType NewTicketType(int capacity)
    {
        var evt = Event.Create(Guid.NewGuid(), 1, "Jaffna Music Night", "", "Jaffna", "Hall", Now.AddDays(10), Now.AddDays(10).AddHours(2), Now);
        return evt.AddTicketType("General", 1500m, capacity, Now);
    }

    [Fact]
    public void MarkPaid_FromPending_SetsPaidAndPaymentIntent()
    {
        var order = NewPendingOrder();

        order.MarkPaid("pi_123", Now.AddMinutes(3));

        order.Status.Should().Be(OrderStatus.Paid);
        order.StripePaymentIntentId.Should().Be("pi_123");
        order.PaidAt.Should().Be(Now.AddMinutes(3));
    }

    [Fact]
    public void MarkPaid_AfterHoldTimePassed_IsStillAllowed()
    {
        // The seats are still held until something releases them, so a payment that
        // lands a little late is honoured.
        var order = NewPendingOrder();

        order.MarkPaid("pi_123", Now.AddMinutes(45));

        order.Status.Should().Be(OrderStatus.Paid);
    }

    [Fact]
    public void MarkPaid_FromCancelled_IsAllowed_ForLatePayments()
    {
        var order = NewPendingOrder();
        order.Cancel(Now);

        order.MarkPaid("pi_123", Now.AddMinutes(1));

        order.Status.Should().Be(OrderStatus.Paid);
    }

    [Fact]
    public void MarkPaid_Twice_Throws()
    {
        var order = NewPendingOrder();
        order.MarkPaid("pi_123", Now);

        var act = () => order.MarkPaid("pi_123", Now);

        act.Should().Throw<InvalidStateException>();
    }

    [Fact]
    public void MarkRefunded_FromCancelled_SetsRefunded()
    {
        var order = NewPendingOrder();
        order.Cancel(Now);

        order.MarkRefunded("pi_999", Now);

        order.Status.Should().Be(OrderStatus.Refunded);
        order.StripePaymentIntentId.Should().Be("pi_999");
        order.PaidAt.Should().BeNull();
    }

    [Fact]
    public void MarkRefunded_WhenPaid_Throws()
    {
        var order = NewPendingOrder();
        order.MarkPaid("pi_123", Now);

        var act = () => order.MarkRefunded("pi_123", Now);

        act.Should().Throw<InvalidStateException>();
    }

    [Fact]
    public void ConfirmSale_MovesHeldToSold_AvailableUnchanged()
    {
        var ticketType = NewTicketType(10);
        ticketType.Hold(4);

        ticketType.ConfirmSale(3);

        ticketType.Held.Should().Be(1);
        ticketType.Sold.Should().Be(3);
        ticketType.Available.Should().Be(6);
    }

    [Fact]
    public void ConfirmSale_MoreThanHeld_Throws()
    {
        var ticketType = NewTicketType(10);
        ticketType.Hold(1);

        var act = () => ticketType.ConfirmSale(2);

        act.Should().Throw<InvalidStateException>();
        ticketType.Sold.Should().Be(0);
    }

    [Fact]
    public void ConfirmSale_Zero_Throws()
    {
        var act = () => NewTicketType(10).ConfirmSale(0);

        act.Should().Throw<InvalidStateException>();
    }
}
