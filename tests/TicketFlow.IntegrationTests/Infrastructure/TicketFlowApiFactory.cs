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

        builder.ConfigureTestServices(services =>
        {
            // Don't try to send real email during tests.
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender, NoOpEmailSender>();

            // Never call the real Stripe: use the recording fake instead.
            services.RemoveAll<IPaymentGateway>();
            services.AddSingleton(Payments);
            services.AddSingleton<IPaymentGateway>(Payments);
        });
    }

    /// <summary>The fake Stripe used by the API in tests; tests inspect what it recorded.</summary>
    public FakePaymentGateway Payments { get; } = new();

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    /// <summary>An email sender that does nothing (tests don't need real emails).</summary>
    private sealed class NoOpEmailSender : IEmailSender
    {
        public Task SendAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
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
