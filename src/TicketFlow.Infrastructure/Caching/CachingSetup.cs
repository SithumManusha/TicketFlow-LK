using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace TicketFlow.Infrastructure.Caching;

/// <summary>
/// Registers the distributed cache:
///  - "ConnectionStrings:Redis" set (Docker compose sets it) -> Redis, shared by all API instances.
///  - not set (tests, a quick local run) -> an in-memory cache inside this process.
/// The code using IDistributedCache is the same either way.
/// </summary>
public static class CachingSetup
{
    public static IServiceCollection AddCaching(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<CachingOptions>(configuration.GetSection(CachingOptions.SectionName));
        services.AddSingleton<CatalogCache>();
        services.AddSingleton<CatalogChangeInterceptor>();

        var redis = configuration.GetConnectionString("Redis");
        if (string.IsNullOrWhiteSpace(redis))
        {
            services.AddDistributedMemoryCache();
            return services;
        }

        var config = ConfigurationOptions.Parse(redis);
        // Don't crash at startup if Redis isn't up yet, and fail fast (1 s) instead of
        // the default 5 s when it is down: the cache is optional, the database is the truth.
        config.AbortOnConnectFail = false;
        config.ConnectTimeout = 1000;
        config.SyncTimeout = 1000;
        config.AsyncTimeout = 1000;

        // ONE connection to Redis for the whole app, also registered in DI so that
        // OpenTelemetry's Redis instrumentation can trace the commands it sends.
        var connection = new Lazy<Task<IConnectionMultiplexer>>(async () => await ConnectionMultiplexer.ConnectAsync(config));
        services.AddSingleton<IConnectionMultiplexer>(_ => connection.Value.GetAwaiter().GetResult());

        services.AddStackExchangeRedisCache(options =>
        {
            options.ConnectionMultiplexerFactory = () => connection.Value;
            options.InstanceName = string.Empty; // our keys already start with "ticketflow:"
        });
        return services;
    }
}
