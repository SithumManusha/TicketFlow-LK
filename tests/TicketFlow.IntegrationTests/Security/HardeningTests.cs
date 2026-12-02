using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using TicketFlow.Application.Auth;
using TicketFlow.IntegrationTests.Infrastructure;

namespace TicketFlow.IntegrationTests.Security;

/// <summary>Rate limiting (429), health checks and security headers.</summary>
[Collection(ApiCollection.Name)]
public class HardeningTests
{
    private readonly TicketFlowApiFactory _factory;

    public HardeningTests(TicketFlowApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Login_SixthAttemptWithinAMinute_Is429WithRetryAfter()
    {
        // A separate copy of the API (same database) with rate limiting switched ON.
        using var limited = _factory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:Enabled", "true"));
        var client = limited.CreateClient();
        var body = new LoginRequest($"nobody-{Guid.NewGuid():N}@test.lk", "WrongPass1");

        var statuses = new List<HttpStatusCode>();
        HttpResponseMessage last = null!;
        for (var i = 0; i < 6; i++)
        {
            last = await client.PostAsJsonAsync("/api/auth/login", body);
            statuses.Add(last.StatusCode);
        }

        statuses.Take(5).Should().OnlyContain(s => s == HttpStatusCode.Unauthorized);
        statuses[5].Should().Be(HttpStatusCode.TooManyRequests);
        last.Headers.RetryAfter.Should().NotBeNull();
        last.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        (await last.Content.ReadAsStringAsync()).Should().Contain("Too many attempts");

        // Other endpoints have their own limits: ping still works.
        (await client.GetAsync("/api/ping")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task HealthLive_And_Ready_AnswerJson()
    {
        var client = _factory.CreateClient();

        var live = await client.GetAsync("/health/live");
        live.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadStatusAsync(live)).Should().Be("Healthy");

        var ready = await client.GetAsync("/health/ready");
        ready.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = JsonDocument.Parse(await ready.Content.ReadAsStringAsync()).RootElement;
        json.GetProperty("status").GetString().Should().Be("Healthy");
        json.GetProperty("checks").EnumerateArray().Should().ContainSingle(c =>
            c.GetProperty("name").GetString() == "postgres" && c.GetProperty("status").GetString() == "Healthy");
    }

    [Fact]
    public async Task Responses_CarrySecurityHeaders()
    {
        var response = await _factory.CreateClient().GetAsync("/api/ping");

        response.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        response.Headers.GetValues("X-Frame-Options").Should().Equal("DENY");
        response.Headers.GetValues("Referrer-Policy").Should().Equal("no-referrer");
        response.Headers.GetValues("Content-Security-Policy").Single().Should().Contain("default-src 'none'");
    }

    [Fact]
    public async Task ErrorResponses_NeverContainExceptionDetails()
    {
        // A malformed JSON body triggers model-binding errors: the answer is a clean
        // ValidationProblem, never a stack trace.
        var response = await _factory.CreateClient().PostAsync("/api/auth/login",
            new StringContent("{ not json", System.Text.Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var text = await response.Content.ReadAsStringAsync();
        text.Should().NotContain("   at ").And.NotContain("Exception");
    }

    private static async Task<string?> ReadStatusAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("status").GetString();
}
