using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Serilog;
using Hangfire;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TicketFlow.Infrastructure.Jobs;
using Microsoft.AspNetCore.HttpOverrides;
using TicketFlow.Api.Health;
using TicketFlow.Api.Middleware;
using TicketFlow.Api.Observability;
using TicketFlow.Api.Security;
using TicketFlow.Api.Realtime;
using TicketFlow.Application;
using TicketFlow.Application.Abstractions;
using TicketFlow.Infrastructure;
using TicketFlow.Infrastructure.Identity;
using TicketFlow.Api.LoadTest;
using TicketFlow.Infrastructure.Persistence.Seed;

var builder = WebApplication.CreateBuilder(args);

// Serilog replaces the default logger. Levels come from the "Serilog" section of
// appsettings.json; where the logs go depends on the environment:
//  - Development: readable one-line text with the request id and user id;
//  - everywhere else: one JSON object per line, which log tools (Azure, Seq, Loki)
//    can search by property (e.g. all lines where UserId = ...).
builder.Host.UseSerilog((context, loggerConfiguration) =>
{
    loggerConfiguration
        .ReadFrom.Configuration(context.Configuration)
        .Enrich.FromLogContext() // picks up RequestId (ASP.NET Core) and UserId (UserLogContextMiddleware)
        .Enrich.WithProperty("Application", "TicketFlow.Api");

    if (context.HostingEnvironment.IsDevelopment() || context.HostingEnvironment.IsEnvironment("Testing"))
    {
        loggerConfiguration.WriteTo.Console(
            outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message:lj} {Properties:j}{NewLine}{Exception}");
    }
    else
    {
        loggerConfiguration.WriteTo.Console(new Serilog.Formatting.Compact.RenderedCompactJsonFormatter());
    }
});

// Request size limits: no request body may be bigger than 1 MB, except where an
// endpoint explicitly allows more (image upload: [RequestSizeLimit(10 MB)]).
// Stops someone tying up the server by uploading a huge body to any endpoint.
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = 1 * 1024 * 1024);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(form => form.MultipartBodyLengthLimit = 10 * 1024 * 1024);

// Behind a reverse proxy / cloud load balancer (Azure App Service, nginx), HTTPS ends
// at the proxy and the app sees plain HTTP. X-Forwarded-For/-Proto tell it the real
// client IP and scheme. Only trust them when we KNOW a proxy is in front, otherwise
// anyone could fake their IP to dodge rate limits ("Security:TrustForwardedHeaders").
var trustForwardedHeaders = builder.Configuration.GetValue("Security:TrustForwardedHeaders", false);
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear(); // the platform's proxy addresses aren't known in advance
    options.KnownProxies.Clear();
});

// Rate limiting (see Security/RateLimitingSetup.cs) and health checks (Health/HealthEndpoints.cs).
builder.Services.AddTicketFlowRateLimiting(builder.Configuration);
builder.Services.AddTicketFlowHealthChecks(builder.Configuration);

// OpenTelemetry traces + metrics (see Observability/ObservabilitySetup.cs). Does nothing
// unless an OTLP endpoint is configured, e.g. the Aspire Dashboard in docker-compose.yml.
builder.Services.AddTicketFlowObservability(builder.Configuration);

// HSTS: tells browsers "only ever use HTTPS for this site" for a year (production only).
builder.Services.AddHsts(options =>
{
    options.MaxAge = TimeSpan.FromDays(365);
    options.IncludeSubDomains = true;
});

// Add services to the container.

// Application layer: FluentValidation validators (see TicketFlow.Application/DependencyInjection.cs).
builder.Services.AddApplication();

// Infrastructure layer: EF Core + PostgreSQL + Identity + JWT token service
// (see TicketFlow.Infrastructure/DependencyInjection.cs).
builder.Services.AddInfrastructure(builder.Configuration);

// Authentication: every request may carry "Authorization: Bearer <jwt>".
// The JwtBearer handler checks the token's signature, issuer, audience and expiry.
var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
    ?? throw new InvalidOperationException("The 'Jwt' configuration section is missing.");
if (string.IsNullOrWhiteSpace(jwtOptions.Key))
{
    throw new InvalidOperationException("Jwt:Key is not configured. Set it with dotnet user-secrets.");
}

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        // Keep claim names as written in the token (e.g. "sub", "email") instead of
        // mapping them to long Microsoft URIs.
        options.MapInboundClaims = false;

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Key)),
            // Allow at most 1 minute of clock difference between servers.
            ClockSkew = TimeSpan.FromMinutes(1),
            // Tell ASP.NET Core which claims hold the name and roles.
            NameClaimType = "name",
            RoleClaimType = JwtTokenService.RoleClaimType
        };

        // SignalR: browsers can't add an Authorization header to a WebSocket, so the
        // SignalR client sends the token as "?access_token=..." instead. We accept it
        // ONLY for /hubs/... URLs, so normal API calls still require the header
        // (tokens in URLs can end up in logs, so we keep that to the minimum).
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(accessToken) && context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                {
                    context.Token = accessToken;
                }
                return Task.CompletedTask;
            }
        };
    });

// SignalR (live updates) + our IRealtimeNotifier that uses it. Replace() swaps out the
// "do nothing" notifier the Infrastructure layer registered by default.
var signalR = builder.Services.AddSignalR();
// Optional Redis "backplane": with SEVERAL API instances behind a load balancer, a
// browser is connected to only one of them. The backplane forwards every SignalR
// message through Redis so all instances can reach all browsers. One instance (the
// default here) doesn't need it, so it is off unless SignalR:UseRedisBackplane=true.
var redisConnection = builder.Configuration.GetConnectionString("Redis");
if (!string.IsNullOrWhiteSpace(redisConnection) && builder.Configuration.GetValue("SignalR:UseRedisBackplane", false))
{
    signalR.AddStackExchangeRedis(redisConnection, options =>
        options.Configuration.ChannelPrefix = StackExchange.Redis.RedisChannel.Literal("ticketflow"));
}
// Clients.User(id) in NotificationsHub uses our JWT's "sub" claim as the user id.
builder.Services.AddSingleton<Microsoft.AspNetCore.SignalR.IUserIdProvider, SubClaimUserIdProvider>();
builder.Services.Replace(ServiceDescriptor.Singleton<IRealtimeNotifier, SignalRRealtimeNotifier>());

// Authorization: decides what an authenticated user may do ([Authorize], roles, policies).
builder.Services.AddAuthorization();

// Global error handling: ProblemDetails gives a standard JSON error format,
// and GlobalExceptionHandler turns unhandled exceptions into a safe 500 response.
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// CORS: the React app runs on a different origin (http://localhost:5173) than the API
// (http://localhost:5107), so the browser blocks its requests unless the API says
// "this origin is allowed". Origins come from config ("Cors:AllowedOrigins"), so
// production can list its real domain. AllowCredentials is needed by SignalR's
// negotiate request; it requires an explicit origin list (never "*").
const string WebCorsPolicy = "web";
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
builder.Services.AddCors(options => options.AddPolicy(WebCorsPolicy, policy => policy
    .WithOrigins(allowedOrigins)
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()
    .WithExposedHeaders("Location")));

builder.Services.AddControllers()
    // Send/receive enums as text ("Pending") instead of numbers (0).
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    // Adds the "Authorize" button to Swagger UI: paste a token and every
    // request from Swagger will send "Authorization: Bearer <token>".
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Paste the accessToken from POST /api/auth/login (without the word Bearer)."
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            Array.Empty<string>()
        }
    });
});

var app = builder.Build();

// Create the roles and the optional admin user if they don't exist yet.
// (This does not run migrations: apply them with "dotnet ef database update".)
try
{
    await RoleSeeder.SeedAsync(app.Services);

    // Demo organizer + published events: on a developer machine, or when a showcase
    // deployment explicitly asks for them with SEED_DEMO=true. A normal production
    // database only gets the 5 categories (from the migrations) and the roles above.
    if (app.Environment.IsDevelopment() || app.Configuration.GetValue("SEED_DEMO", false))
    {
        await DevDataSeeder.SeedAsync(app.Services);
    }

    // k6 load test users (only when ASPNETCORE_ENVIRONMENT=LoadTest, see docs/load-test.md).
    if (app.Environment.IsLoadTest())
    {
        await app.SeedLoadTestDataAsync();
    }
}
catch (Exception ex)
{
    // Keep the API running even if the database is not reachable yet.
    Log.Error(ex, "Role/admin seeding failed. Is the database running and migrated?");
}

// Configure the HTTP request pipeline. ORDER MATTERS: each middleware sees the
// request in this order (and the response in reverse).

if (trustForwardedHeaders)
{
    app.UseForwardedHeaders(); // first, so everything after sees the real client IP/scheme
}

// Security headers on every response (Security/SecurityHeadersMiddleware.cs).
app.UseMiddleware<TicketFlow.Api.Security.SecurityHeadersMiddleware>();

// Writes one tidy log line per HTTP request (method, path, status code, duration).
// Placed BEFORE UseExceptionHandler so it logs the final status code the client
// receives (e.g. 409 from GlobalExceptionHandler) instead of a generic 500.
app.UseSerilogRequestLogging(options =>
{
    // Extra properties on the request log line.
    options.EnrichDiagnosticContext = (diagnostics, http) =>
    {
        diagnostics.Set("UserId", http.User.FindFirst("sub")?.Value ?? "anonymous");
        diagnostics.Set("ClientIp", http.Connection.RemoteIpAddress?.ToString() ?? "unknown");
    };
});

// Catches exceptions from everything registered after it and runs GlobalExceptionHandler,
// which never sends exception text or stack traces to the client (in any environment).
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    // Swagger UI = interactive API docs. Development only: in production it would
    // advertise every endpoint to attackers.
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseHsts();
}

// Redirect http:// to https:// (does nothing when no HTTPS port is configured, e.g.
// inside a container where the platform handles HTTPS).
app.UseHttpsRedirection();

// Serves files from wwwroot, e.g. uploaded event images at /uploads/events/xyz.png.
app.UseStaticFiles();

// CORS must run before authentication so browser "preflight" (OPTIONS) requests,
// which carry no token, get their CORS answer instead of a 401.
app.UseCors(WebCorsPolicy);

// Order matters: first find out WHO the user is, then check WHAT they may do.
app.UseAuthentication();
app.UseMiddleware<UserLogContextMiddleware>(); // after authentication: now we know the user id
app.UseRateLimiter(); // after authentication: per-user limits need the user id
app.UseAuthorization();

app.MapControllers();

// /health/live and /health/ready (no rate limiting, no login).
app.MapTicketFlowHealthChecks();

// Load test helpers: these endpoints exist ONLY in the LoadTest environment.
if (app.Environment.IsLoadTest())
{
    app.MapLoadTestEndpoints();
}

// Live update endpoints (SignalR hubs).
app.MapHub<EventsHub>("/hubs/events");
app.MapHub<CheckInsHub>("/hubs/checkins");
app.MapHub<NotificationsHub>("/hubs/notifications");

// Background jobs (Hangfire). Disabled in the "Testing" environment (tests run jobs directly).
if (BackgroundJobsSetup.IsEnabled(app.Configuration))
{
    BackgroundJobsSetup.RegisterRecurringJobs(app.Services.GetRequiredService<IRecurringJobManager>());

    // The Hangfire dashboard (/hangfire) shows queued, running and failed jobs and lets
    // you re-run them, so it must not be public. Simplest safe choice: ONLY in Development,
    // and Hangfire's default filter then only allows requests from this machine (localhost).
    // (A production version would check for the Admin role instead.)
    if (app.Environment.IsDevelopment())
    {
        app.UseHangfireDashboard("/hangfire");
    }
}

app.Run();

/// <summary>
/// Makes the auto-generated Program class visible to the integration tests, so
/// WebApplicationFactory&lt;Program&gt; can start this API in memory.
/// </summary>
public partial class Program
{
}
