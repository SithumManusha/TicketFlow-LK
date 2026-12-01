using FluentValidation;

namespace TicketFlow.Application.Events;

// FluentValidation validators: each class describes the rules for one request type.
// They are registered automatically by AddApplication() (AddValidatorsFromAssembly),
// and services call IValidator<T>.ValidateAsync(...) before doing any work.

/// <summary>
/// Rules shared by CreateEventRequest and UpdateEventRequest.
/// (Checking that the CategoryId really exists needs the database, so the service does it.)
/// </summary>
public abstract class EventDetailsValidator<T> : AbstractValidator<T> where T : IEventDetailsRequest
{
    protected EventDetailsValidator()
    {
        RuleFor(x => x.Title)
            .NotEmpty().WithMessage("Title is required.")
            .Length(3, 150).WithMessage("Title must be between 3 and 150 characters.");

        RuleFor(x => x.Description)
            .NotNull().WithMessage("Description is required.")
            .MaximumLength(4000).WithMessage("Description must be at most 4000 characters.");

        RuleFor(x => x.City)
            .NotEmpty().WithMessage("City is required.")
            .MaximumLength(80);

        RuleFor(x => x.Venue)
            .NotEmpty().WithMessage("Venue is required.")
            .MaximumLength(150);

        RuleFor(x => x.CategoryId)
            .GreaterThan(0).WithMessage("Choose a category.");

        // Must() runs our own check; DateTime.UtcNow is read each time the rule runs.
        RuleFor(x => x.StartsAt)
            .Must(startsAt => ToUtc(startsAt) > DateTime.UtcNow)
            .WithMessage("The event must start in the future.");

        RuleFor(x => x.EndsAt)
            .Must((request, endsAt) => ToUtc(endsAt) > ToUtc(request.StartsAt))
            .WithMessage("The event must end after it starts.");
    }

    // Same rule as the Event entity: times without a zone are treated as UTC.
    private static DateTime ToUtc(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime();
}

/// <summary>Validates POST /api/organizer/events.</summary>
public sealed class CreateEventRequestValidator : EventDetailsValidator<CreateEventRequest>
{
}

/// <summary>Validates PUT /api/organizer/events/{id}.</summary>
public sealed class UpdateEventRequestValidator : EventDetailsValidator<UpdateEventRequest>
{
}

/// <summary>Validates ticket type create/update requests.</summary>
public sealed class TicketTypeRequestValidator : AbstractValidator<TicketTypeRequest>
{
    public TicketTypeRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Ticket type name is required.")
            .MaximumLength(100);

        RuleFor(x => x.PriceLkr)
            .InclusiveBetween(0m, 1_000_000m).WithMessage("Price must be between LKR 0 and LKR 1,000,000.")
            .PrecisionScale(10, 2, ignoreTrailingZeros: true).WithMessage("Price can have at most 2 decimal places.");

        RuleFor(x => x.Capacity)
            .InclusiveBetween(1, 100_000).WithMessage("Capacity must be between 1 and 100,000.");
    }
}

/// <summary>Validates POST /api/organizer/events/{id}/staff.</summary>
public sealed class AssignStaffRequestValidator : AbstractValidator<AssignStaffRequest>
{
    public AssignStaffRequestValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Email is required.")
            .EmailAddress().WithMessage("Enter a valid email address.");
    }
}
