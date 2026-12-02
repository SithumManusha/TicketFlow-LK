using FluentAssertions;
using FluentValidation.Results;
using TicketFlow.Application.Common;

namespace TicketFlow.UnitTests.Common;

/// <summary>The Result type that services return instead of throwing for expected failures.</summary>
public class ResultTests
{
    [Fact]
    public void Success_HasValue_AndNoErrors()
    {
        var result = Result<int>.Success(42);

        result.Succeeded.Should().BeTrue();
        result.Value.Should().Be(42);
        result.ErrorType.Should().Be(ErrorType.None);
        result.Errors.Should().BeEmpty();
        result.FieldErrors.Should().BeEmpty();
    }

    [Fact]
    public void Failure_KeepsTypeAndMessages()
    {
        var result = Result<int>.Failure(ErrorType.Conflict, new[] { "a", "b" });

        result.Succeeded.Should().BeFalse();
        result.Value.Should().Be(0);
        result.ErrorType.Should().Be(ErrorType.Conflict);
        result.Errors.Should().Equal("a", "b");
    }

    [Fact]
    public void FieldError_IsAValidationErrorForThatField()
    {
        var result = Result<string>.FieldError("CategoryId", "Category does not exist.");

        result.ErrorType.Should().Be(ErrorType.Validation);
        result.FieldErrors.Should().ContainKey("CategoryId").WhoseValue.Should().Equal("Category does not exist.");
    }

    [Fact]
    public void Invalid_GroupsFluentValidationErrorsByField()
    {
        var validation = new ValidationResult(new[]
        {
            new ValidationFailure("Title", "Too short"),
            new ValidationFailure("Title", "Bad characters"),
            new ValidationFailure("City", "Required"),
        });

        var result = Result<object>.Invalid(validation);

        result.ErrorType.Should().Be(ErrorType.Validation);
        result.Errors.Should().HaveCount(3);
        result.FieldErrors["Title"].Should().Equal("Too short", "Bad characters");
        result.FieldErrors["City"].Should().Equal("Required");
    }
}
