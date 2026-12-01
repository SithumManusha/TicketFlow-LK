using FluentAssertions;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Exceptions;

namespace TicketFlow.UnitTests.Bookings;

/// <summary>Hold / Release / SoldOut rules on a ticket type.</summary>
public class TicketTypeHoldTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private static TicketType NewTicketType(int capacity)
    {
        var evt = Event.Create(Guid.NewGuid(), 1, "Galle Music Night", "", "Galle", "Fort", Now.AddDays(10), Now.AddDays(10).AddHours(3), Now);
        return evt.AddTicketType("General", 1500m, capacity, Now);
    }

    [Fact]
    public void Hold_ReducesAvailable()
    {
        var ticketType = NewTicketType(5);

        ticketType.Hold(3);

        ticketType.Held.Should().Be(3);
        ticketType.Available.Should().Be(2);
    }

    [Fact]
    public void Hold_ExactlyAllRemaining_IsAllowed()
    {
        var ticketType = NewTicketType(5);

        ticketType.Hold(5);

        ticketType.Available.Should().Be(0);
    }

    [Fact]
    public void Hold_MoreThanAvailable_ThrowsSoldOutWithNumbers()
    {
        var ticketType = NewTicketType(5);
        ticketType.Hold(4);

        var act = () => ticketType.Hold(2);

        var ex = act.Should().Throw<SoldOutException>().Which;
        ex.Available.Should().Be(1);
        ex.Requested.Should().Be(2);
        ex.Message.Should().Be("Only 1 tickets left for General.");
        ticketType.Held.Should().Be(4); // unchanged
    }

    [Fact]
    public void SoldOutException_IsAnInvalidStateException()
    {
        // So the global handler maps it to 409 even if nobody catches it.
        new SoldOutException("VIP", 0, 1).Should().BeAssignableTo<InvalidStateException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Hold_ZeroOrNegative_Throws(int quantity)
    {
        var act = () => NewTicketType(5).Hold(quantity);

        act.Should().Throw<InvalidStateException>();
    }

    [Fact]
    public void Release_GivesSeatsBack()
    {
        var ticketType = NewTicketType(5);
        ticketType.Hold(3);

        ticketType.Release(2);

        ticketType.Held.Should().Be(1);
        ticketType.Available.Should().Be(4);
    }

    [Fact]
    public void Release_MoreThanHeld_Throws()
    {
        var ticketType = NewTicketType(5);
        ticketType.Hold(1);

        var act = () => ticketType.Release(2);

        act.Should().Throw<InvalidStateException>();
        ticketType.Held.Should().Be(1); // never below zero
    }

    [Fact]
    public void Release_ZeroOrNegative_Throws()
    {
        var ticketType = NewTicketType(5);
        ticketType.Hold(1);

        var act = () => ticketType.Release(0);

        act.Should().Throw<InvalidStateException>();
    }
}
