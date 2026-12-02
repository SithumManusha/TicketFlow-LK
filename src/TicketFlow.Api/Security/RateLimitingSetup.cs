using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace TicketFlow.Api.Security;

/// <summary>
/// RATE LIMITING: caps how often one client may call an endpoint, so a single
/// person or bot can't guess passwords by the thousand, spam sign-ups, or hammer
/// checkout. Built into ASP.NET Core 8 (Microsoft.AspNetCore.RateLimiting).
///
/// Two algorithms are used:
///  - Fixed window ("5 per minute"): simple and strict, good for login/register.
///    The counter resets at the end of each minute.
///  - Token bucket ("bucket of 10 tokens, refilled at 10 per minute"): allows a
///    short burst (e.g. reserve + checkout quickly) but limits the sustained rate.
///
/// Partitions = who gets their own counter: per IP address for anonymous auth
/// endpoints, per logged-in user (JWT "sub") for orders and check-in.
/// Over the limit -> 429 Too Many Requests + a Retry-After header.
///
/// "RateLimiting:Enabled" = false turns every policy into "no limit" (integration
/// tests use that so 50 parallel buyers aren't blocked).
/// </summary>
public static class RateLimitingSetup
{
    public const string Login = "login";
    public const string Register = "register";
    public const string ResendConfirmation = "resend-confirmation";
    public const string Refresh = "refresh";
    public const string Orders = "orders";
    public const string CheckIn = "checkin";

    public static IServiceCollection AddTicketFlowRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var enabled = configuration.GetValue("RateLimiting:Enabled", true);

        services.AddRateLimiter(options =>
        {
            // Per IP, fixed window: auth endpoints that anyone can call without logging in.
            options.AddPolicy(Login, ctx => PerIp(ctx, enabled, permitPerMinute: configuration.GetValue("RateLimiting:LoginPerMinute", 5)));
            options.AddPolicy(Register, ctx => PerIp(ctx, enabled, permitPerMinute: configuration.GetValue("RateLimiting:RegisterPerMinute", 5)));
            options.AddPolicy(ResendConfirmation, ctx => PerIp(ctx, enabled, permitPerMinute: 3));
            options.AddPolicy(Refresh, ctx => PerIp(ctx, enabled, permitPerMinute: 30));

            // Per user, token bucket: buying and scanning.
            options.AddPolicy(Orders, ctx => PerUser(ctx, enabled, bucketSize: 10, refillPerMinute: 10));
            options.AddPolicy(CheckIn, ctx => PerUser(ctx, enabled, bucketSize: 60, refillPerMinute: 120)); // a busy gate scans fast

            options.OnRejected = WriteTooManyRequestsAsync;
        });

        return services;
    }

    private static RateLimitPartition<string> PerIp(HttpContext context, bool enabled, int permitPerMinute)
    {
        // RemoteIpAddress is the real client only if forwarded headers are configured
        // correctly behind a proxy (see Security:TrustForwardedHeaders in docs/configuration.md).
        var key = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (!enabled)
        {
            return RateLimitPartition.GetNoLimiter(key);
        }

        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0 // don't make callers wait in a queue: answer 429 straight away
        });
    }

    private static RateLimitPartition<string> PerUser(HttpContext context, bool enabled, int bucketSize, int refillPerMinute)
    {
        // Logged-in user id from the JWT; fall back to the IP for anonymous calls.
        var key = context.User.FindFirst("sub")?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (!enabled)
        {
            return RateLimitPartition.GetNoLimiter(key);
        }

        return RateLimitPartition.GetTokenBucketLimiter(key, _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = bucketSize,
            TokensPerPeriod = refillPerMinute,
            ReplenishmentPeriod = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    }

    /// <summary>429 as ProblemDetails JSON (like every other error) with Retry-After in seconds.</summary>
    private static async ValueTask WriteTooManyRequestsAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait) ? wait : TimeSpan.FromMinutes(1);
        var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));

        var response = context.HttpContext.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;
        response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);

        await response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Too Many Requests",
            Detail = $"Too many attempts. Please wait {seconds} seconds and try again.",
            Instance = context.HttpContext.Request.Path
        }, options: null, contentType: "application/problem+json", cancellationToken);
    }
}
