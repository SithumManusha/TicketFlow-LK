using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using TicketFlow.Infrastructure.Observability;

namespace TicketFlow.Infrastructure.Caching;

/// <summary>
/// A small, safe wrapper around IDistributedCache (Redis in Docker, in-memory otherwise)
/// for the public event catalogue.
///
/// INVALIDATION BY VERSION NUMBER: every cache key contains the current "catalog
/// version" (e.g. events:list:v=3f2a...:...). When an organizer publishes, edits or
/// cancels an event, we simply store a NEW version. All old keys are then never asked
/// for again and expire on their own after their short lifetime. That is much simpler
/// (and safer) than finding and deleting every cached page that might show the event.
///
/// THE CACHE IS OPTIONAL: if Redis is down, every call here quietly returns "not
/// cached" and the app reads the database as usual. After a failure we skip the cache
/// for 30 seconds, so requests don't each wait for a Redis timeout.
/// </summary>
public sealed class CatalogCache
{
    private const string VersionKey = "ticketflow:catalog:version";
    private static readonly TimeSpan PauseAfterFailure = TimeSpan.FromSeconds(30);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IDistributedCache _cache;
    private readonly TicketFlowMetrics _metrics;
    private readonly ILogger<CatalogCache> _logger;
    private long _pausedUntilTicks;

    public CatalogCache(IDistributedCache cache, TicketFlowMetrics metrics, ILogger<CatalogCache> logger)
    {
        _cache = cache;
        _metrics = metrics;
        _logger = logger;
    }

    private bool Paused => DateTime.UtcNow.Ticks < Interlocked.Read(ref _pausedUntilTicks);

    /// <summary>The current catalog version (creates one the first time).</summary>
    public async Task<string?> GetVersionAsync(CancellationToken cancellationToken)
    {
        if (Paused) return null;
        try
        {
            var version = await _cache.GetStringAsync(VersionKey, cancellationToken);
            if (version is null)
            {
                version = Guid.NewGuid().ToString("N")[..12];
                await _cache.SetStringAsync(VersionKey, version, cancellationToken);
            }

            return version;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Fail(ex);
            return null;
        }
    }

    /// <summary>Something in the catalogue changed: make every cached page/detail stale at once.</summary>
    public async Task BumpVersionAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _cache.SetStringAsync(VersionKey, Guid.NewGuid().ToString("N")[..12], cancellationToken);
            _logger.LogDebug("Catalog cache version bumped");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // If Redis is down nothing can be served from it either, so this is safe to ignore.
            Fail(ex);
        }
    }

    /// <summary>Read a cached value (null = not cached). Counts hits and misses.</summary>
    public async Task<T?> GetAsync<T>(string key, string kind, CancellationToken cancellationToken) where T : class
    {
        if (Paused) return null;
        try
        {
            var bytes = await _cache.GetAsync(key, cancellationToken);
            var tag = new KeyValuePair<string, object?>("kind", kind);
            if (bytes is null)
            {
                _metrics.CacheMisses.Add(1, tag);
                _logger.LogDebug("Cache MISS {Key}", key);
                return null;
            }

            _metrics.CacheHits.Add(1, tag);
            _logger.LogDebug("Cache HIT {Key}", key);
            return JsonSerializer.Deserialize<T>(bytes, Json);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Fail(ex);
            return null;
        }
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        if (Paused) return;
        try
        {
            await _cache.SetAsync(key, JsonSerializer.SerializeToUtf8Bytes(value, Json),
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = lifetime }, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Fail(ex);
        }
    }

    private void Fail(Exception ex)
    {
        Interlocked.Exchange(ref _pausedUntilTicks, DateTime.UtcNow.Add(PauseAfterFailure).Ticks);
        _logger.LogWarning(ex, "Cache unavailable; reading from the database for the next {Seconds} s", PauseAfterFailure.TotalSeconds);
    }
}
