using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TicketFlow.Domain.Constants;

namespace TicketFlow.Infrastructure.Identity;

/// <summary>
/// Runs once at startup: makes sure the 4 roles exist and, if Seed:AdminEmail /
/// Seed:AdminPassword are configured, that an Admin user exists.
/// It is safe to run many times: it only creates what is missing.
/// It does NOT apply migrations; run "dotnet ef database update" yourself.
/// </summary>
public static class RoleSeeder
{
    public static async Task SeedAsync(IServiceProvider services)
    {
        // Identity services are "scoped" (one per request), so create a scope for startup work.
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;

        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RoleSeeder));
        var roleManager = provider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var userManager = provider.GetRequiredService<UserManager<ApplicationUser>>();
        var configuration = provider.GetRequiredService<IConfiguration>();

        // 1. Roles
        foreach (var role in Roles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                await roleManager.CreateAsync(new IdentityRole<Guid>(role));
                logger.LogInformation("Created role {Role}", role);
            }
        }

        // 2. Admin user (optional, only if configured in user-secrets / environment)
        var adminEmail = configuration["Seed:AdminEmail"];
        var adminPassword = configuration["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(adminEmail) || string.IsNullOrWhiteSpace(adminPassword))
        {
            logger.LogInformation("Seed:AdminEmail/Seed:AdminPassword not set; skipping admin user.");
            return;
        }

        var admin = await userManager.FindByEmailAsync(adminEmail);
        if (admin is null)
        {
            admin = new ApplicationUser
            {
                UserName = adminEmail,
                Email = adminEmail,
                EmailConfirmed = true,
                FullName = "TicketFlow Admin",
                CreatedAt = DateTime.UtcNow
            };

            var result = await userManager.CreateAsync(admin, adminPassword);
            if (!result.Succeeded)
            {
                logger.LogError("Could not create admin user: {Errors}",
                    string.Join("; ", result.Errors.Select(e => e.Description)));
                return;
            }

            logger.LogInformation("Created admin user {Email}", adminEmail);
        }
        else if (!admin.EmailConfirmed)
        {
            // Admin created before email confirmation existed: mark it confirmed
            // so the admin can still log in now that confirmation is required.
            admin.EmailConfirmed = true;
            await userManager.UpdateAsync(admin);
            logger.LogInformation("Marked admin user {Email} as email-confirmed", adminEmail);
        }

        if (!await userManager.IsInRoleAsync(admin, Roles.Admin))
        {
            await userManager.AddToRoleAsync(admin, Roles.Admin);
        }
    }
}
