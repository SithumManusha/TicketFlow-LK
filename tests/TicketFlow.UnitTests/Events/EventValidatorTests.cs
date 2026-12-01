using FluentAssertions;
using FluentValidation.TestHelper;
using TicketFlow.Application.Events;

namespace TicketFlow.UnitTests.Events;

/// <summary>
/// Tests for the FluentValidation rules. TestValidate + ShouldHaveValidationErrorFor
/// come from FluentValidation.TestHelper and check exactly which field failed.
/// </summary>
public class EventValidatorTests
{
    private static readonly DateTime Future = DateTime.UtcNow.AddDays(30);

    private static CreateEventRequest ValidEvent() =>
        new(1, "Kandy Esala Cultural Show", "Traditional dance and drumming.", "Kandy", "Kandy City Centre",
            Future, Future.AddHours(4));

    // ---------------------------------------------------------- events

    [Fact]
    public void ValidEvent_Passes()
    {
        new CreateEventRequestValidator().TestValidate(ValidEvent()).ShouldNotHaveAnyValidationErrors();
    }

    [Theory]
    [InlineData("")]
    [InlineData("ab")]
    public void Title_TooShortOrEmpty_Fails(string title)
    {
        var result = new CreateEventRequestValidator().TestValidate(ValidEvent() with { Title = title });

        result.ShouldHaveValidationErrorFor(x => x.Title);
    }

    [Fact]
    public void Title_Over150Chars_Fails()
    {
        var result = new CreateEventRequestValidator().TestValidate(ValidEvent() with { Title = new string('a', 151) });

        result.ShouldHaveValidationErrorFor(x => x.Title);
    }

    [Fact]
    public void Description_Over4000Chars_Fails()
    {
        var result = new CreateEventRequestValidator().TestValidate(ValidEvent() with { Description = new string('d', 4001) });

        result.ShouldHaveValidationErrorFor(x => x.Description);
    }

    [Fact]
    public void MissingCityAndVenue_Fail()
    {
        var result = new CreateEventRequestValidator().TestValidate(ValidEvent() with { City = "", Venue = " " });

        result.ShouldHaveValidationErrorFor(x => x.City);
        result.ShouldHaveValidationErrorFor(x => x.Venue);
    }

    [Fact]
    public void StartInThePast_Fails()
    {
        var past = DateTime.UtcNow.AddDays(-1);
        var result = new CreateEventRequestValidator().TestValidate(ValidEvent() with { StartsAt = past, EndsAt = past.AddHours(2) });

        result.ShouldHaveValidationErrorFor(x => x.StartsAt);
    }

    [Fact]
    public void EndBeforeStart_Fails()
    {
        var result = new CreateEventRequestValidator().TestValidate(ValidEvent() with { EndsAt = Future.AddHours(-1) });

        result.ShouldHaveValidationErrorFor(x => x.EndsAt);
    }

    [Fact]
    public void UpdateValidator_UsesSameRules()
    {
        var request = new UpdateEventRequest(1, "ab", "", "", "", Future, Future.AddHours(1));

        var result = new UpdateEventRequestValidator().TestValidate(request);

        result.ShouldHaveValidationErrorFor(x => x.Title);
        result.ShouldHaveValidationErrorFor(x => x.City);
    }

    // ---------------------------------------------------------- ticket types

    [Theory]
    [InlineData(0, 1)]           // free ticket, 1 seat
    [InlineData(1_000_000, 100_000)] // the maximums
    [InlineData(2500.50, 250)]
    public void TicketType_ValidValues_Pass(decimal price, int capacity)
    {
        new TicketTypeRequestValidator().TestValidate(new TicketTypeRequest("General", price, capacity))
            .ShouldNotHaveAnyValidationErrors();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1_000_000.01)]
    [InlineData(10.555)]
    public void TicketType_BadPrice_Fails(decimal price)
    {
        new TicketTypeRequestValidator().TestValidate(new TicketTypeRequest("General", price, 10))
            .ShouldHaveValidationErrorFor(x => x.PriceLkr);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100_001)]
    public void TicketType_BadCapacity_Fails(int capacity)
    {
        new TicketTypeRequestValidator().TestValidate(new TicketTypeRequest("General", 100m, capacity))
            .ShouldHaveValidationErrorFor(x => x.Capacity);
    }

    [Fact]
    public void TicketType_EmptyName_Fails()
    {
        new TicketTypeRequestValidator().TestValidate(new TicketTypeRequest("", 100m, 10))
            .ShouldHaveValidationErrorFor(x => x.Name);
    }

    // ---------------------------------------------------------- staff

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    public void Staff_InvalidEmail_Fails(string email)
    {
        new AssignStaffRequestValidator().TestValidate(new AssignStaffRequest(email))
            .ShouldHaveValidationErrorFor(x => x.Email);
    }

    [Fact]
    public void Staff_ValidEmail_Passes()
    {
        new AssignStaffRequestValidator().TestValidate(new AssignStaffRequest("gate@ticketflow.lk"))
            .IsValid.Should().BeTrue();
    }
}
