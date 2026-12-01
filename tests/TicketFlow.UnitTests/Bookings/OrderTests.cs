using FluentAssertions;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Domain.Exceptions;

namespace TicketFlow.UnitTests.Bookings;

/// <summary>Business rules of the Order entity: totals, the 10-minute hold, cancel and expire.</summary>
public class OrderTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private static Order NewPendingOrder() =>
        Order.CreatePending(Guid.NewGuid(), Guid.NewGuid(), new[]
        {
            (Guid.NewGuid(), 2, 7500m),   // 2 x VIP
            (Guid.NewGuid(), 3, 2500.50m) // 3 x General
        }, Now);

    [Fact]
    public void CreatePending_CalculatesTotalAndItems()
    {
        var order = NewPendingOrder();

        order.Status.Should().Be(OrderStatus.Pending);
        order.Items.Should().HaveCount(2);
        order.TotalLkr.Should().Be(2 * 7500m + 3 * 2500.50m); // 22,501.50
        order.Items.Should().OnlyContain(i => i.OrderId == order.Id);
    }

    [Fact]
    public void CreatePending_HoldsForTenMinutesByDefault()
    {
        NewPendingOrder().ExpiresAt.Should().Be(Now.AddMinutes(10));
    }

    [Fact]
    public void CreatePending_CustomHoldMinutes()
    {
        var order = Order.CreatePending(Guid.NewGuid(), Guid.NewGuid(), new[] { (Guid.NewGuid(), 1, 100m) }, Now, holdMinutes: 3);

        order.ExpiresAt.Should().Be(Now.AddMinutes(3));
    }

    [Fact]
    public void CreatePending_WithoutItems_Throws()
    {
        var act = () => Order.CreatePending(Guid.NewGuid(), Guid.NewGuid(),
            Array.Empty<(Guid, int, decimal)>(), Now);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void CreatePending_ZeroQuantity_Throws()
    {
        var act = () => Order.CreatePending(Guid.NewGuid(), Guid.NewGuid(), new[] { (Guid.NewGuid(), 0, 100m) }, Now);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void IsExpired_OnlyAfterExpiresAt()
    {
        var order = NewPendingOrder();

        order.IsExpired(Now.AddMinutes(9)).Should().BeFalse();
        order.IsExpired(Now.AddMinutes(10)).Should().BeTrue();
    }

    [Fact]
    public void Cancel_WhenPending_SetsCancelled()
    {
        var order = NewPendingOrder();

        order.Cancel(Now);

        order.Status.Should().Be(OrderStatus.Cancelled);
    }

    [Fact]
    public void Cancel_Twice_Throws()
    {
        var order = NewPendingOrder();
        order.Cancel(Now);

        var act = () => order.Cancel(Now);

        act.Should().Throw<InvalidStateException>();
    }

    [Fact]
    public void Expire_BeforeExpiresAt_Throws()
    {
        var order = NewPendingOrder();

        var act = () => order.Expire(Now.AddMinutes(5));

        act.Should().Throw<InvalidStateException>().WithMessage("*not expired*");
        order.Status.Should().Be(OrderStatus.Pending);
    }

    [Fact]
    public void Expire_AfterExpiresAt_SetsExpired()
    {
        var order = NewPendingOrder();

        order.Expire(Now.AddMinutes(11));

        order.Status.Should().Be(OrderStatus.Expired);
        order.IsExpired(Now.AddMinutes(11)).Should().BeTrue();
    }

    [Fact]
    public void Expire_WhenCancelled_Throws()
    {
        var order = NewPendingOrder();
        order.Cancel(Now);

        var act = () => order.Expire(Now.AddHours(1));

        act.Should().Throw<InvalidStateException>();
    }
}
