using FluentAssertions;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Domain.Exceptions;

namespace TicketFlow.UnitTests.Events;

/// <summary>The Event rules not covered by EventTests: editing, images, times and ticket edits.</summary>
public class EventMoreRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    private static Event NewDraft() =>
        Event.Create(Guid.NewGuid(), 1, "Galle Literary Evening", "Poetry", "Galle", "Fort Hall", Now.AddDays(10), Now.AddDays(10).AddHours(2), Now);

    [Fact]
    public void Create_TrimsTextAndSetsTimestamps()
    {
        var evt = Event.Create(Guid.NewGuid(), 2, "  Title  ", " Desc ", " Kandy ", " Hall ", Now.AddDays(1), Now.AddDays(1).AddHours(1), Now);

        evt.Title.Should().Be("Title");
        evt.Description.Should().Be("Desc");
        evt.City.Should().Be("Kandy");
        evt.Venue.Should().Be("Hall");
        evt.CreatedAt.Should().Be(Now);
        evt.UpdatedAt.Should().Be(Now);
        evt.Id.Should().NotBeEmpty();
    }

    [Fact]
    public void Create_EndBeforeStart_Throws()
    {
        var act = () => Event.Create(Guid.NewGuid(), 1, "Bad", "", "Colombo", "Hall", Now.AddDays(2), Now.AddDays(1), Now);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Times_WithoutZoneAreTreatedAsUtc_LocalTimesAreConverted()
    {
        var unspecified = new DateTime(2027, 1, 10, 18, 0, 0, DateTimeKind.Unspecified);
        var evt = Event.Create(Guid.NewGuid(), 1, "Zone test", "", "Colombo", "Hall", unspecified, unspecified.AddHours(2), Now);

        evt.StartsAt.Kind.Should().Be(DateTimeKind.Utc);
        evt.StartsAt.Should().Be(new DateTime(2027, 1, 10, 18, 0, 0, DateTimeKind.Utc));

        var local = new DateTime(2027, 1, 10, 18, 0, 0, DateTimeKind.Local);
        evt.UpdateDetails(1, "Zone test", "", "Colombo", "Hall", local, local.AddHours(2), Now);
        evt.StartsAt.Should().Be(local.ToUniversalTime());
    }

    [Fact]
    public void UpdateDetails_ChangesFieldsAndUpdatedAt()
    {
        var evt = NewDraft();
        var later = Now.AddHours(1);

        evt.UpdateDetails(3, "New title", "New", "Jaffna", "Stadium", Now.AddDays(20), Now.AddDays(20).AddHours(5), later);

        evt.CategoryId.Should().Be(3);
        evt.Title.Should().Be("New title");
        evt.City.Should().Be("Jaffna");
        evt.UpdatedAt.Should().Be(later);
    }

    [Fact]
    public void SetImage_StoresUrl_ButNotWhenCancelled()
    {
        var evt = NewDraft();
        evt.SetImage("/uploads/events/a.png", Now);
        evt.ImageUrl.Should().Be("/uploads/events/a.png");

        evt.Cancel(Now);
        var act = () => evt.SetImage("/uploads/events/b.png", Now);

        act.Should().Throw<InvalidStateException>();
        evt.ImageUrl.Should().Be("/uploads/events/a.png");
    }

    [Fact]
    public void Cancel_Twice_Throws()
    {
        var evt = NewDraft();
        evt.Cancel(Now);

        var act = () => evt.Cancel(Now);

        act.Should().Throw<InvalidStateException>();
        evt.Status.Should().Be(EventStatus.Cancelled);
    }

    [Fact]
    public void UpdateTicketType_ChangesIt_AndKeepsNamesUnique()
    {
        var evt = NewDraft();
        var general = evt.AddTicketType("General", 1000m, 100, Now);
        evt.AddTicketType("VIP", 5000m, 10, Now);

        evt.UpdateTicketType(general.Id, "General Admission", 1200m, 150, Now);
        general.Name.Should().Be("General Admission");
        general.PriceLkr.Should().Be(1200m);
        general.Capacity.Should().Be(150);

        // Renaming to its own name (different case) is fine; to another type's name is not.
        evt.UpdateTicketType(general.Id, "general admission", 1200m, 150, Now);
        var duplicate = () => evt.UpdateTicketType(general.Id, "vip", 1200m, 150, Now);
        duplicate.Should().Throw<InvalidStateException>();
    }

    [Fact]
    public void UpdateTicketType_UnknownId_Throws()
    {
        var evt = NewDraft();

        var act = () => evt.UpdateTicketType(Guid.NewGuid(), "X", 1m, 1, Now);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void UpdateTicketType_WhenCancelled_Throws()
    {
        var evt = NewDraft();
        var general = evt.AddTicketType("General", 1000m, 100, Now);
        evt.Cancel(Now);

        var act = () => evt.UpdateTicketType(general.Id, "General", 1000m, 50, Now);

        act.Should().Throw<InvalidStateException>();
    }

    [Fact]
    public void EventStaff_And_CheckIn_KeepTheirValues()
    {
        var eventId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var ticketId = Guid.NewGuid();

        var staff = new EventStaff(eventId, userId, Now);
        var checkIn = new CheckIn(ticketId, eventId, userId, Now);

        staff.Should().BeEquivalentTo(new { EventId = eventId, UserId = userId, AssignedAt = Now });
        checkIn.Should().BeEquivalentTo(new { TicketId = ticketId, EventId = eventId, StaffUserId = userId, ScannedAt = Now });
        checkIn.Id.Should().NotBeEmpty();
    }
}
