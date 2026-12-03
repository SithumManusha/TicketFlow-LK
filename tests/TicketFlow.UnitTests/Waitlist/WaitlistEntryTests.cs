using FluentAssertions;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Domain.Exceptions;

namespace TicketFlow.UnitTests.Waitlist;

/// <summary>The waitlist entry's allowed state changes (Waiting -> Offered -> Accepted/Expired).</summary>
public class WaitlistEntryTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc);

    private static WaitlistEntry NewEntry(int quantity = 1) =>
        WaitlistEntry.Join(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), quantity, Now);

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void Join_RejectsQuantityOutsideOneToFour(int quantity)
    {
        var act = () => NewEntry(quantity);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Offer_ThenAccept()
    {
        var entry = NewEntry();
        var orderId = Guid.NewGuid();

        entry.Offer(orderId, Now, Now.AddMinutes(WaitlistEntry.OfferMinutes));
        entry.Status.Should().Be(WaitlistStatus.Offered);
        entry.OfferOrderId.Should().Be(orderId);
        entry.OfferExpiresAt.Should().Be(Now.AddMinutes(15));

        entry.Accept();
        entry.Status.Should().Be(WaitlistStatus.Accepted);
        entry.IsActive.Should().BeFalse();
    }

    [Fact]
    public void CannotBeOfferedTwice()
    {
        var entry = NewEntry();
        entry.Offer(Guid.NewGuid(), Now, Now.AddMinutes(15));

        var again = () => entry.Offer(Guid.NewGuid(), Now, Now.AddMinutes(15));
        again.Should().Throw<InvalidStateException>();
    }

    [Fact]
    public void WaitingEntry_CannotExpireOrAccept_ButCanBeCancelled()
    {
        var entry = NewEntry();

        ((Action)entry.Expire).Should().Throw<InvalidStateException>();
        ((Action)entry.Accept).Should().Throw<InvalidStateException>();

        entry.Cancel();
        entry.Status.Should().Be(WaitlistStatus.Cancelled);
        ((Action)entry.Cancel).Should().Throw<InvalidStateException>();
    }
}
