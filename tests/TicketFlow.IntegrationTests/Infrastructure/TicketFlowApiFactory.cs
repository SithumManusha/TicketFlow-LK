using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TicketFlow.Application.Abstractions;
using TicketFlow.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

namespace TicketFlow.IntegrationTests.Infrastructure;

/// <summary>
/// Starts the WHOLE API in memory against a REAL PostgreSQL running in a Docker
/// container (Testcontainers). Concurrency bugs only show up with a real database
/// and real parallel transactions, so an in-memory fake would prove nothing here.
///
/// IAsyncLifetime: xUnit calls InitializeAsync before the first test (start the
/// container, run migrations) and DisposeAsync after the last (remove the container).
/// Shared by all tests through the "api" collection, so the container starts once.
///
/// Requires Docker Desktop to be running.
/// </summary>
public sealed class TicketFlowApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16")
        .WithDatabase("ticketflow_tests")
        .Build();

    // A fresh random signing key for every test run (never a real secret).
    private readonly string _jwtKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));

    /// <summary>Test-only Stripe webhook secret (random per run, not a real Stripe secret).</summary>
    public string WebhookSecret { get; } = "whsec_test_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        // Apply all EF migrations BEFORE the API starts, so the role seeder that
        // runs at startup finds the tables and creates the roles.
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(_postgres.GetConnectionString())
            .Options;
        await using var db = new AppDbContext(options);
        await db.Database.MigrateAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // "Testing" environment: user-secrets are NOT loaded (Development only) and the
        // demo data seeder does NOT run (Program.cs only calls it in Development).
        builder.UseEnvironment("Testing");

        // UseSetting values are visible to Program.cs from the very start, including
        // the code that reads the connection string and Jwt section while building.
        builder.UseSetting("ConnectionStrings:Default", _postgres.GetConnectionString() + ";Maximum Pool Size=200");
        builder.UseSetting("Jwt:Key", _jwtKey);

        // A made-up webhook secret: tests sign their fake Stripe webhooks with it.
        builder.UseSetting("Stripe:WebhookSecret", WebhookSecret);

        // Random QR signing key for this test run.
        builder.UseSetting("Qr:SigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

        // No Hangfire server in tests: tests call the job classes directly, so timing
        // is under their control (and no background thread changes data mid-test).
        builder.UseSetting("Hangfire:Enabled", "false");

        // No rate limits in tests (50 parallel buyers share one "IP" here).
        // RateLimitingTests turns them back on in its own copy of the API.
        builder.UseSetting("RateLimiting:Enabled", "false");

        builder.ConfigureTestServices(services =>
        {
            // Never send real email: record it so tests can check what was "sent".
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);

            // Never call the real Stripe: use the recording fake instead.
            services.RemoveAll<IPaymentGateway>();
            services.AddSingleton(Payments);
            services.AddSingleton<IPaymentGateway>(Payments);

            // Record queued background jobs instead of running them.
            services.RemoveAll<IBackgroundJobs>();
            services.AddSingleton<IBackgroundJobs>(Jobs);
        });
    }

    /// <summary>The fake Stripe used by the API in tests; tests inspect what it recorded.</summary>
    public FakePaymentGateway Payments { get; } = new();

    /// <summary>Every email the API "sent" during the tests.</summary>
    public CapturingEmailSender Emails { get; } = new();

    /// <summary>Every background job the API queued during the tests.</summary>
    public RecordingBackgroundJobs Jobs { get; } = new();

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

/// <summary>An email sender that only records emails (thread-safe).</summary>
public sealed class CapturingEmailSender : IEmailSender
{
    public sealed record SentEmail(string To, string Subject, string Html, IReadOnlyList<EmailAttachment> Attachments);

    public System.Collections.Concurrent.ConcurrentBag<SentEmail> Sent { get; } = new();

    public Task SendAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken = default) =>
        SendAsync(to, subject, htmlBody, Array.Empty<EmailAttachment>(), cancellationToken);

    public Task SendAsync(string to, string subject, string htmlBody, IReadOnlyList<EmailAttachment> attachments, CancellationToken cancellationToken = default)
    {
        Sent.Add(new SentEmail(to, subject, htmlBody, attachments));
        return Task.CompletedTask;
    }

    public List<SentEmail> To(string email) => Sent.Where(e => e.To == email).ToList();
}

/// <summary>Records queued jobs instead of running them.</summary>
public sealed class RecordingBackgroundJobs : IBackgroundJobs
{
    public System.Collections.Concurrent.ConcurrentBag<Guid> TicketEmailsQueued { get; } = new();

    public void EnqueueTicketEmail(Guid orderId) => TicketEmailsQueued.Add(orderId);

    public System.Collections.Concurrent.ConcurrentBag<Guid> WaitlistRunsQueued { get; } = new();

    public void EnqueueWaitlist(Guid ticketTypeId) => WaitlistRunsQueued.Add(ticketTypeId);
}

/// <summary>
/// Every test class marked [Collection(ApiCollection.Name)] shares ONE factory
/// (one container, one API) and xUnit runs those classes one after another.
/// </summary>
[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<TicketFlowApiFactory>
{
    public const string Name = "api";
}
