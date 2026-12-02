using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Application.Auth;
using TicketFlow.Infrastructure.Identity;

namespace TicketFlow.IntegrationTests.Infrastructure;

/// <summary>An HttpClient that is logged in as a fresh user, plus that user's id.</summary>
public sealed record LoggedInClient(HttpClient Client, Guid UserId, string Email);

/// <summary>Helpers to get HTTP clients that talk to the in-memory API.</summary>
public static class ApiClients
{
    /// <summary>
    /// Registers a new user over HTTP, marks the email confirmed directly in the
    /// database (no real email in tests), logs in over HTTP and returns a client
    /// that sends "Authorization: Bearer &lt;token&gt;" on every request.
    /// </summary>
    /// <param name="extraRoles">Roles to add (e.g. GateStaff) BEFORE logging in, so they are in the token.</param>
    public static async Task<LoggedInClient> CreateLoggedInClientAsync(this TicketFlowApiFactory factory, params string[] extraRoles)
    {
        var client = factory.CreateClient();
        var email = $"http-{Guid.NewGuid():N}@test.lk";
        const string password = "Passw0rdTest";

        var register = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, password, "HTTP Buyer"));
        register.StatusCode.Should().Be(HttpStatusCode.Created);

        Guid userId;
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByEmailAsync(email);
            user!.EmailConfirmed = true; // skip the email link in tests
            await users.UpdateAsync(user);
            userId = user.Id;

            foreach (var role in extraRoles)
            {
                await users.AddToRoleAsync(user, role);
            }
        }

        var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = await login.Content.ReadFromJsonAsync<AuthResponse>();

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return new LoggedInClient(client, userId, email);
    }
}
