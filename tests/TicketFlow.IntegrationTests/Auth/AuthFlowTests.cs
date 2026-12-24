using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Application.Auth;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.IntegrationTests.Infrastructure;

namespace TicketFlow.IntegrationTests.Auth;

/// <summary>
/// The whole account flow over HTTP: register, the confirmation email (captured by
/// the fake email sender), confirm, login, refresh-token rotation, reuse detection, logout.
/// </summary>
[Collection(ApiCollection.Name)]
public partial class AuthFlowTests
{
    private const string Password = "Passw0rdFlow";
    private readonly TicketFlowApiFactory _factory;

    public AuthFlowTests(TicketFlowApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Register_Confirm_Login_Refresh_ReuseDetection_Logout()
    {
        var client = _factory.CreateClient();
        var email = $"flow-{Guid.NewGuid():N}@test.lk";

        // Register -> 201, and a confirmation email with a link was "sent".
        (await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, Password, "Flow User")))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        var mail = _factory.Emails.To(email).Should().ContainSingle().Subject;
        var link = WebUtility.HtmlDecode(HrefRegex().Match(mail.Html).Groups[1].Value);
        link.Should().Contain("/api/auth/confirm-email?userId=");

        // Duplicate registration -> 400 with Identity's messages.
        (await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, Password, "Flow User")))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Login before confirming: wrong password -> 401, right password -> 403.
        (await LoginAsync(client, email, "WrongPass1")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await LoginAsync(client, email, Password)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // A tampered link fails, the real one works.
        (await client.GetAsync(Regex.Replace(link, "token=[^&]+", "token=bogus"))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync(new Uri(link).PathAndQuery)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Resend for a confirmed account: 200 but no new email.
        (await client.PostAsJsonAsync("/api/auth/resend-confirmation", new ResendConfirmationRequest(email))).StatusCode.Should().Be(HttpStatusCode.OK);
        _factory.Emails.To(email).Should().HaveCount(1);

        // Login -> tokens; /me shows who we are.
        var login = await (await LoginAsync(client, email, Password)).Content.ReadFromJsonAsync<AuthResponse>();
        login!.Roles.Should().Equal("Attendee");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        var me = await client.GetFromJsonAsync<CurrentUserDto>("/api/auth/me");
        me!.Email.Should().Be(email);
        me.Name.Should().Be("Flow User");

        // Refresh rotates the pair.
        var refreshed = await RefreshAsync(client, login.RefreshToken);
        refreshed.StatusCode.Should().Be(HttpStatusCode.OK);
        var pair2 = await refreshed.Content.ReadFromJsonAsync<AuthResponse>();
        pair2!.RefreshToken.Should().NotBe(login.RefreshToken);

        // Re-using the OLD refresh token = theft suspected: 401 and the newer one dies too.
        (await RefreshAsync(client, login.RefreshToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await RefreshAsync(client, pair2.RefreshToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Fresh login, then logout revokes that refresh token.
        var login3 = await (await LoginAsync(client, email, Password)).Content.ReadFromJsonAsync<AuthResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login3!.AccessToken);
        (await client.PostAsJsonAsync("/api/auth/logout", new RefreshTokenRequest(login3.RefreshToken))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await RefreshAsync(client, login3.RefreshToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ConfirmationLink_StillWorks_AfterTheApiRestarts()
    {
        var email = $"restart-{Guid.NewGuid():N}@test.lk";
        (await _factory.CreateClient().PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, Password, "Restart User")))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        var link = WebUtility.HtmlDecode(HrefRegex().Match(_factory.Emails.To(email).Single().Html).Groups[1].Value);

        // The signing key is in the database, not only on this machine's disk.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.DataProtectionKeys.CountAsync()).Should().BeGreaterThan(0);
        }

        // A second copy of the API on the same database accepts the link.
        await using var restarted = _factory.WithWebHostBuilder(_ => { });
        (await restarted.CreateClient().GetAsync(new Uri(link).PathAndQuery)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ResendConfirmation_UnknownEmail_Is200_AndSendsNothing()
    {
        var client = _factory.CreateClient();
        var unknown = $"nobody-{Guid.NewGuid():N}@test.lk";

        (await client.PostAsJsonAsync("/api/auth/resend-confirmation", new ResendConfirmationRequest(unknown))).StatusCode.Should().Be(HttpStatusCode.OK);

        _factory.Emails.To(unknown).Should().BeEmpty();
    }

    [Fact]
    public async Task ResendConfirmation_UnconfirmedAccount_SendsASecondEmail()
    {
        var client = _factory.CreateClient();
        var email = $"resend-{Guid.NewGuid():N}@test.lk";
        await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, Password, "Resend User"));

        await client.PostAsJsonAsync("/api/auth/resend-confirmation", new ResendConfirmationRequest(email));

        _factory.Emails.To(email).Should().HaveCount(2);
    }

    [Fact]
    public async Task Refresh_UnknownToken_Is401_AndMeWithoutToken_Is401()
    {
        var client = _factory.CreateClient();

        (await RefreshAsync(client, "not-a-real-token")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Register_WeakPassword_Is400()
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/auth/register", new RegisterRequest($"weak-{Guid.NewGuid():N}@test.lk", "weak", "Weak"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));

    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshToken) =>
        client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(refreshToken));

    [GeneratedRegex("href=\"([^\"]+)\"")]
    private static partial Regex HrefRegex();
}
