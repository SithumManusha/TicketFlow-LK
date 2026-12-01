using FluentAssertions;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Domain.Exceptions;

namespace TicketFlow.UnitTests.Events;

/// <summary>
/// Tests the business rules of the Event aggregate and its ticket types.
/// No database needed: we create entities in memory and call their methods.
/// </summary>
public class EventTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    private static Event NewDraft(DateTime? startsAt = null)
    {
        var start = startsAt ?? Now.AddDays(30);
        return Event.Create(Guid.NewGuid(), 1, "Colombo Jazz Night", "Live jazz by the sea.",
            "Colombo", "Galle Face Hotel", start, start.AddHours(3), Now);
    }

    [Fact]
    public void Create_StartsAsDraft()
    {
        NewDraft().Status.Should().Be(EventStatus.Draft);
    }

    [Fact]
    public void Publish_WithTicketTypeAndFutureDate_Succeeds()
    {
        var evt = NewDraft();
        evt.AddTicketType("General", 2500m, 200, Now);

        evt.Publish(Now);

        evt.Status.Should().Be(EventStatus.Published);
    }

    [Fact]
    public void Publish_WithoutTicketTypes_Throws()
    {
        var evt = NewDraft();

        var act = () => evt.Publish(Now);

        act.Should().Throw<InvalidStateException>().WithMessage("*ticket type*");
    }

    [Fact]
    public void Publish_WhenStartIsInThePast_Throws()
    {
        var evt = NewDraft(startsAt: Now.AddDays(1));
        evt.AddTicketType("General", 1000m, 50, Now);

        // Pretend we try to publish two days later, after it started.
        var act = () => evt.Publish(Now.AddDays(2));

        act.Should().Throw<InvalidStateException>().WithMessage("*already started*");
    }

    [Fact]
    public void Publish_WhenAlreadyPublished_Throws()
    {
        var evt = NewDraft();
        evt.AddTicketType("General", 1000m, 50, Now);
        evt.Publish(Now);

        var act = () => evt.Publish(Now);

        act.Should().Throw<InvalidStateException>().WithMessage("*Draft*");
    }

    [Fact]
    public void Publish_WhenCancelled_Throws()
    {
        var evt = NewDraft();
        evt.AddTicketType("General", 1000m, 50, Now);
        evt.Cancel(Now);

        var act = () => evt.Publish(Now);

        act.Should().Throw<InvalidStateException>();
        evt.Status.Should().Be(EventStatus.Cancelled);
    }

    [Fact]
    public void UpdateDetails_WhenCancelled_Throws()
    {
        var evt = NewDraft();
        evt.Cancel(Now);

        var act = () => evt.UpdateDetails(1, "New title", "", "Kandy", "Hall", Now.AddDays(5), Now.AddDays(6), Now);

        act.Should().Throw<InvalidStateException>();
    }

    [Fact]
    public void AddTicketType_DuplicateNameIgnoringCase_Throws()
    {
        var evt = NewDraft();
        evt.AddTicketType("VIP", 7500m, 50, Now);

        var act = () => evt.AddTicketType("  vip ", 9000m, 10, Now);

        act.Should().Throw<InvalidStateException>().WithMessage("*already exists*");
        evt.TicketTypes.Should().HaveCount(1);
    }

    [Fact]
    public void AddTicketType_WhenCancelled_Throws()
    {
        var evt = NewDraft();
        evt.Cancel(Now);

        var act = () => evt.AddTicketType("General", 1000m, 10, Now);

        act.Should().Throw<InvalidStateException>();
    }

    [Fact]
    public void TicketType_CapacityBelowSoldPlusHeld_Throws()
    {
        var evt = NewDraft();
        var ticketType = evt.AddTicketType("General", 1000m, 10, Now);
        ticketType.Hold(6); // 6 seats taken by buyers in checkout

        var act = () => ticketType.UpdateDetails("General", 1000m, 5);

        act.Should().Throw<InvalidStateException>().WithMessage("*6*");
        ticketType.Capacity.Should().Be(10);
    }

    [Fact]
    public void TicketType_CapacityEqualToSoldPlusHeld_IsAllowed()
    {
        var evt = NewDraft();
        var ticketType = evt.AddTicketType("General", 1000m, 10, Now);
        ticketType.Hold(6);

        ticketType.UpdateDetails("General", 1200m, 6);

        ticketType.Capacity.Should().Be(6);
        ticketType.Available.Should().Be(0);
    }

    [Fact]
    public void TicketType_HoldMoreThanAvailable_Throws()
    {
        var evt = NewDraft();
        var ticketType = evt.AddTicketType("General", 1000m, 3, Now);

        var act = () => ticketType.Hold(4);

        act.Should().Throw<InvalidStateException>();
        ticketType.Held.Should().Be(0);
    }
}
