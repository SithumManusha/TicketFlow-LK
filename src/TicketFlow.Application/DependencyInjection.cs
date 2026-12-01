using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace TicketFlow.Application;

/// <summary>
/// Registers everything the Application layer provides.
/// Program.cs calls builder.Services.AddApplication().
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // Finds every AbstractValidator<T> in this project and registers it as IValidator<T>,
        // so services can simply ask for IValidator<CreateEventRequest> in their constructor.
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);

        return services;
    }
}
