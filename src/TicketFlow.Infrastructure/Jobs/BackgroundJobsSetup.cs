using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TicketFlow.Application.Abstractions;
using TicketFlow.Infrastructure.Tickets;

namespace TicketFlow.Infrastructure.Jobs;

/// <summary>
/// Hangfire = background jobs stored in the database. A job queued here survives a
/// server restart, failed jobs are retried automatically (with increasing delays),
/// and recurring jobs run on a schedule (like cron). Its tables live in their own
/// PostgreSQL schema "hangfire", separate from ours.
/// </summary>
public static class BackgroundJobsSetup
{
    public const string ReleaseExpiredHoldsJobId = "release-expired-holds";
    public const string EventRemindersJobId = "event-reminders";
    public const string MissingTicketEmailsJobId = "send-missing-ticket-emails";

    /// <summary>"Hangfire:Enabled" (default true). Integration tests set it to false and run jobs directly.</summary>
    public static bool IsEnabled(IConfiguration configuration) => configuration.GetValue("Hangfire:Enabled", true);

    public static IServiceCollection AddBackgroundJobs(this IServiceCollection services, IConfiguration configuration, string connectionString)
    {
        // The jobs themselves are normal classes resolved from DI (Hangfire creates a
        // scope per job run, so each run gets its own DbContext).
        services.AddScoped<ReleaseExpiredHoldsJob>();
        services.AddScoped<SendTicketEmailJob>();
        services.AddScoped<EventReminderJob>();
        services.AddScoped<SendMissingTicketEmailsJob>();
        services.AddScoped<ProcessWaitlistJob>();
        services.AddSingleton<TicketPdfGenerator>();

        if (!IsEnabled(configuration))
        {
            services.AddSingleton<IBackgroundJobs, LoggingOnlyBackgroundJobs>();
            return services;
        }

        services.AddHangfire(config => config
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(
                options => options.UseNpgsqlConnection(connectionString),
                new PostgreSqlStorageOptions { SchemaName = "hangfire" }));

        // The "server" is the part that actually runs jobs, inside this API process.
        services.AddHangfireServer(options => options.WorkerCount = Math.Min(Environment.ProcessorCount, 4));

        services.AddSingleton<IBackgroundJobs, HangfireBackgroundJobs>();
        return services;
    }

    /// <summary>Registers (or updates) the recurring schedules. Called once at startup.</summary>
    public static void RegisterRecurringJobs(IRecurringJobManager recurringJobs)
    {
        recurringJobs.AddOrUpdate<ReleaseExpiredHoldsJob>(ReleaseExpiredHoldsJobId, job => job.RunAsync(CancellationToken.None), Cron.Minutely());
        recurringJobs.AddOrUpdate<EventReminderJob>(EventRemindersJobId, job => job.RunAsync(CancellationToken.None), Cron.Hourly());
        recurringJobs.AddOrUpdate<SendMissingTicketEmailsJob>(MissingTicketEmailsJobId, job => job.RunAsync(CancellationToken.None), "*/5 * * * *");
    }
}

/// <summary>IBackgroundJobs using Hangfire: the call returns immediately; a worker runs the job.</summary>
public sealed class HangfireBackgroundJobs : IBackgroundJobs
{
    private readonly IBackgroundJobClient _client;

    public HangfireBackgroundJobs(IBackgroundJobClient client)
    {
        _client = client;
    }

    // Hangfire stores "call SendTicketEmailJob.RunAsync(orderId)" in the database and a
    // worker runs it. CancellationToken.None is replaced by Hangfire's own token at run time.
    public void EnqueueTicketEmail(Guid orderId) =>
        _client.Enqueue<SendTicketEmailJob>(job => job.RunAsync(orderId, CancellationToken.None));

    public void EnqueueWaitlist(Guid ticketTypeId) =>
        _client.Enqueue<ProcessWaitlistJob>(job => job.RunAsync(ticketTypeId, CancellationToken.None));
}

/// <summary>Used when Hangfire is disabled: just logs. (Tests replace it with a recording fake.)</summary>
public sealed class LoggingOnlyBackgroundJobs : IBackgroundJobs
{
    private readonly ILogger<LoggingOnlyBackgroundJobs> _logger;

    public LoggingOnlyBackgroundJobs(ILogger<LoggingOnlyBackgroundJobs> logger)
    {
        _logger = logger;
    }

    public void EnqueueTicketEmail(Guid orderId) =>
        _logger.LogInformation("Hangfire disabled: tickets email for order {OrderId} not queued", orderId);

    public void EnqueueWaitlist(Guid ticketTypeId) =>
        _logger.LogInformation("Hangfire disabled: waitlist run for ticket type {TicketTypeId} not queued", ticketTypeId);
}
