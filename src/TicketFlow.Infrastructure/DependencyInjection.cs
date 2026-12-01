using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure;

/// <summary>
/// One place to register everything the Infrastructure layer provides.
/// The API calls builder.Services.AddInfrastructure(builder.Configuration)
/// so Program.cs does not need to know about EF Core or Npgsql details.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // Read "ConnectionStrings:Default". In development this comes from
        // user-secrets (never from appsettings.json, so the password is not in git).
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Connection string 'Default' is not configured.");

        // Register AppDbContext to use PostgreSQL. A new context is created per HTTP request.
        services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));

        return services;
    }
}
