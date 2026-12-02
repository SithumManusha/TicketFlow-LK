using FluentAssertions;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Domain.Exceptions;

namespace TicketFlow.UnitTests.Tickets;

/// <summary>Ticket rules: issuing and one-time use.</summary>
public class TicketTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 18, 0, 0, DateTimeKind.Utc);

    private static Ticket NewTicket() =>
        Ticket.Issue(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Now, id => $"CODE-{id:N}");

    [Fact]
    public void Issue_UsesItsOwnIdForTheCode()
    {
        var ticket = NewTicket();

        ticket.Code.Should().Be($"CODE-{ticket.Id:N}");
        ticket.Status.Should().Be(TicketStatus.Valid);
    }

    [Fact]
    public void MarkUsed_SetsUsedAndTime()
    {
        var ticket = NewTicket();

        ticket.MarkUsed(Now.AddMinutes(5));

        ticket.Status.Should().Be(TicketStatus.Used);
        ticket.UsedAt.Should().Be(Now.AddMinutes(5));
    }

    [Fact]
    public void MarkUsed_Twice_Throws()
    {
        var ticket = NewTicket();
        ticket.MarkUsed(Now);

        var act = () => ticket.MarkUsed(Now.AddMinutes(1));

        act.Should().Throw<InvalidStateException>();
        ticket.UsedAt.Should().Be(Now);
    }
}
