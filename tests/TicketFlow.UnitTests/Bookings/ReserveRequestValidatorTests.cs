using FluentValidation.TestHelper;
using TicketFlow.Application.Bookings;

namespace TicketFlow.UnitTests.Bookings;

/// <summary>Validation rules for POST /api/orders.</summary>
public class ReserveRequestValidatorTests
{
    private readonly ReserveRequestValidator _validator = new();

    private static ReserveRequest Request(params (Guid Id, int Qty)[] items) =>
        new(items.Select(i => new ReserveItem(i.Id, i.Qty)).ToList());

    [Fact]
    public void OneValidItem_Passes()
    {
        _validator.TestValidate(Request((Guid.NewGuid(), 2))).ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void TwoTypesTotallingTen_Passes()
    {
        _validator.TestValidate(Request((Guid.NewGuid(), 4), (Guid.NewGuid(), 6))).ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Empty_Fails()
    {
        _validator.TestValidate(new ReserveRequest(new List<ReserveItem>())).ShouldHaveValidationErrorFor(x => x.Items);
    }

    [Fact]
    public void NullItems_Fails()
    {
        _validator.TestValidate(new ReserveRequest(null!)).ShouldHaveValidationErrorFor(x => x.Items);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    [InlineData(-3)]
    public void QuantityOutOfRange_Fails(int quantity)
    {
        _validator.TestValidate(Request((Guid.NewGuid(), quantity))).ShouldHaveValidationErrorFor("Items[0].Quantity");
    }

    [Fact]
    public void MoreThanTenInTotal_Fails()
    {
        _validator.TestValidate(Request((Guid.NewGuid(), 6), (Guid.NewGuid(), 5))).ShouldHaveValidationErrorFor(x => x.Items);
    }

    [Fact]
    public void DuplicateTicketType_Fails()
    {
        var id = Guid.NewGuid();
        _validator.TestValidate(Request((id, 1), (id, 2))).ShouldHaveValidationErrorFor(x => x.Items);
    }

    [Fact]
    public void EmptyTicketTypeId_Fails()
    {
        _validator.TestValidate(Request((Guid.Empty, 1))).ShouldHaveValidationErrorFor("Items[0].TicketTypeId");
    }
}
