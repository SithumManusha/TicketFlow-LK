using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Application.Abstractions;
using TicketFlow.Application.Auth;
using TicketFlow.Infrastructure.Identity;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure;

/// <summary>
/// One place to register everything the Infrastructure layer provides.
/// The API calls builder.Services.AddInfrastructure(builder.Configuration)
/// so Program.cs does not need to know about EF Core, Npgsql or Identity details.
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

        // ASP.NET Core Identity: user + role management, password hashing, lockout.
        // AddIdentityCore (not AddIdentity) because we use JWTs, not cookies.
        services
            .AddIdentityCore<ApplicationUser>(options =>
            {
                // Password rules
                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireNonAlphanumeric = false;

                // One account per email address
                options.User.RequireUniqueEmail = true;

                // Email confirmation comes on Day 4
                options.SignIn.RequireConfirmedEmail = false;

                // Lock the account for 5 minutes after 5 wrong passwords
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>();

        // JWT settings from the "Jwt" config section (Key comes from user-secrets).
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));

        // Our own services. Scoped = one instance per HTTP request.
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddScoped<IAuthService, AuthService>();

        return services;
    }
}
