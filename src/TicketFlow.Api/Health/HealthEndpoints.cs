using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace TicketFlow.Api.Health;

/// <summary>
/// HEALTH CHECKS: URLs that hosting platforms (Docker, Azure, Kubernetes) call to
/// ask "is this app OK?".
///  - /health/live  : "is the process running?" Checks NOTHING else, so a slow
///                    database never makes the platform kill and restart the app.
///  - /health/ready : "can it serve requests?" Checks PostgreSQL. A load balancer
///                    stops sending traffic while this fails.
/// Both answer JSON like {"status":"Healthy","checks":[{"name":"postgres",...}]}.
/// </summary>
public static class HealthEndpoints
{
    private const string ReadyTag = "ready";

    public static IServiceCollection AddTicketFlowHealthChecks(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default") ?? string.Empty;

        services.AddHealthChecks()
            // Runs "SELECT 1" against the database; times out quickly so the endpoint stays fast.
            .AddNpgSql(connectionString, name: "postgres", tags: new[] { ReadyTag }, timeout: TimeSpan.FromSeconds(3));

        return services;
    }

    public static void MapTicketFlowHealthChecks(this IEndpointRouteBuilder app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false, // run no checks: just "the app answers"
            ResponseWriter = WriteJsonAsync
        }).AllowAnonymous();

        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(ReadyTag),
            ResponseWriter = WriteJsonAsync
        }).AllowAnonymous();
    }

    private static Task WriteJsonAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json";
        var body = new
        {
            status = report.Status.ToString(),
            totalDurationMs = Math.Round(report.TotalDuration.TotalMilliseconds, 1),
            checks = report.Entries.Select(e => new
            {
                name = e.Key,
                status = e.Value.Status.ToString(),
                durationMs = Math.Round(e.Value.Duration.TotalMilliseconds, 1),
                // Only a short message: never exception details or connection strings.
                description = e.Value.Status == HealthStatus.Healthy ? null : "Check failed"
            })
        };
        return context.Response.WriteAsync(JsonSerializer.Serialize(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }
}
