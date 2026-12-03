using Npgsql;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using TicketFlow.Infrastructure.Observability;

namespace TicketFlow.Api.Observability;

/// <summary>
/// OpenTelemetry: TRACES (what happened during one request, step by step, with timings)
/// and METRICS (counters and histograms over time), sent over OTLP to a collector.
/// In development that collector is the Aspire Dashboard container (docker-compose.yml),
/// which you open at http://localhost:18888.
///
/// What gets recorded:
///  - every HTTP request handled (AspNetCore) and sent (HttpClient, e.g. Stripe);
///  - every SQL command (Npgsql; EF Core goes through Npgsql, so its queries show too);
///  - every Redis command (StackExchange.Redis);
///  - Hangfire background jobs;
///  - our own spans ("ReserveAsync", "StripeWebhook") and counters (TicketFlowMetrics).
///
/// OFF CLEANLY: if no endpoint is configured (tests, a plain "dotnet run" without the
/// dashboard), nothing is registered at all: no exporter, no background threads, no
/// connection attempts. Set either "OpenTelemetry:OtlpEndpoint" in appsettings or the
/// standard OTEL_EXPORTER_OTLP_ENDPOINT environment variable to turn it on.
/// </summary>
public static class ObservabilitySetup
{
    public const string ServiceName = "ticketflow-api";

    public static IServiceCollection AddTicketFlowObservability(this IServiceCollection services, IConfiguration configuration)
    {
        var endpoint = configuration["OpenTelemetry:OtlpEndpoint"];
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            endpoint = configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];
        }

        if (string.IsNullOrWhiteSpace(endpoint) || !Uri.TryCreate(endpoint, UriKind.Absolute, out var otlpUri))
        {
            return services; // no collector -> no telemetry, nothing else changes
        }

        services.AddOpenTelemetry()
            // "Resource" = who is sending: shows up as the service name in the dashboard.
            .ConfigureResource(resource => resource.AddService(
                serviceName: ServiceName,
                serviceVersion: typeof(ObservabilitySetup).Assembly.GetName().Version?.ToString()))
            .WithTracing(tracing => tracing
                .AddSource(TicketFlowMetrics.SourceName)
                .AddAspNetCoreInstrumentation(options =>
                {
                    // Health probes and the Hangfire dashboard's polling would flood the
                    // trace list with noise; leave them out.
                    options.Filter = context =>
                        !context.Request.Path.StartsWithSegments("/health") &&
                        !context.Request.Path.StartsWithSegments("/hangfire");
                    options.RecordException = true;
                })
                .AddHttpClientInstrumentation()
                .AddNpgsql()
                .AddProcessor(new DropOrphanDatabaseSpansProcessor()) // hides Hangfire's queue polling
                .AddRedisInstrumentation() // uses the IConnectionMultiplexer from CachingSetup, if Redis is configured
                .AddHangfireInstrumentation()
                .AddOtlpExporter(options => options.Endpoint = otlpUri))
            .WithMetrics(metrics => metrics
                .AddMeter(TicketFlowMetrics.SourceName)
                .AddMeter("Npgsql")
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddOtlpExporter(options => options.Endpoint = otlpUri));

        return services;
    }
}
