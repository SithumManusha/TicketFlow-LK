using FluentAssertions;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Domain.Exceptions;

namespace TicketFlow.UnitTests.Organizers;

/// <summary>
/// Tests the business rules inside OrganizerProfile: only a Pending
/// application can be approved or rejected.
/// </summary>
public class OrganizerProfileTests
{
    private static readonly DateTime Created = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Reviewed = new(2026, 12, 2, 9, 30, 0, DateTimeKind.Utc);

    private static OrganizerProfile NewPendingProfile() =>
        new(Guid.NewGuid(), "UoM Music Society", "+94771234567", Created);

    [Fact]
    public void NewProfile_IsPending()
    {
        var profile = NewPendingProfile();

        profile.Status.Should().Be(OrganizerStatus.Pending);
        profile.ReviewedAt.Should().BeNull();
    }

    [Fact]
    public void Approve_WhenPending_SetsApprovedAndReviewedAt()
    {
        var profile = NewPendingProfile();

        profile.Approve(Reviewed);

        profile.Status.Should().Be(OrganizerStatus.Approved);
        profile.ReviewedAt.Should().Be(Reviewed);
        profile.RejectionReason.Should().BeNull();
    }

    [Fact]
    public void Reject_WhenPending_SetsRejectedReasonAndReviewedAt()
    {
        var profile = NewPendingProfile();

        profile.Reject("  Missing documents  ", Reviewed);

        profile.Status.Should().Be(OrganizerStatus.Rejected);
        profile.ReviewedAt.Should().Be(Reviewed);
        profile.RejectionReason.Should().Be("Missing documents");
    }

    [Fact]
    public void Approve_WhenAlreadyApproved_Throws()
    {
        var profile = NewPendingProfile();
        profile.Approve(Reviewed);

        var act = () => profile.Approve(Reviewed);

        act.Should().Throw<InvalidStateException>();
    }

    [Fact]
    public void Approve_WhenRejected_Throws()
    {
        var profile = NewPendingProfile();
        profile.Reject("No", Reviewed);

        var act = () => profile.Approve(Reviewed);

        act.Should().Throw<InvalidStateException>();
        profile.Status.Should().Be(OrganizerStatus.Rejected);
    }

    [Fact]
    public void Reject_WhenAlreadyApproved_Throws()
    {
        var profile = NewPendingProfile();
        profile.Approve(Reviewed);

        var act = () => profile.Reject("Changed my mind", Reviewed);

        act.Should().Throw<InvalidStateException>();
        profile.Status.Should().Be(OrganizerStatus.Approved);
    }

    [Fact]
    public void Reject_WithEmptyReason_Throws()
    {
        var profile = NewPendingProfile();

        var act = () => profile.Reject(" ", Reviewed);

        act.Should().Throw<ArgumentException>();
        profile.Status.Should().Be(OrganizerStatus.Pending);
    }
}
