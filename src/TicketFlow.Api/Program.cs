using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Serilog;
using Hangfire;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TicketFlow.Infrastructure.Jobs;
using TicketFlow.Api.Middleware;
using TicketFlow.Api.Realtime;
using TicketFlow.Application;
using TicketFlow.Application.Abstractions;
using TicketFlow.Infrastructure;
using TicketFlow.Infrastructure.Identity;
using TicketFlow.Infrastructure.Persistence.Seed;

var builder = WebApplication.CreateBuilder(args);

// Serilog replaces the default logger. Its settings (levels, sinks such as Console)
// are read from the "Serilog" section of appsettings.json.
builder.Host.UseSerilog((context, loggerConfiguration) =>
    loggerConfiguration.ReadFrom.Configuration(context.Configuration));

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
builder.Services.AddSignalR();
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

    // Demo organizer + published events, ONLY on a developer machine.
    if (app.Environment.IsDevelopment())
    {
        await DevDataSeeder.SeedAsync(app.Services);
    }
}
catch (Exception ex)
{
    // Keep the API running even if the database is not reachable yet.
    Log.Error(ex, "Role/admin seeding failed. Is the database running and migrated?");
}

// Configure the HTTP request pipeline.

// Writes one tidy log line per HTTP request (method, path, status code, duration).
// Placed BEFORE UseExceptionHandler so it logs the final status code the client
// receives (e.g. 409 from GlobalExceptionHandler) instead of a generic 500.
app.UseSerilogRequestLogging();

// Catches exceptions from everything registered after it and runs GlobalExceptionHandler.
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

// Serves files from wwwroot, e.g. uploaded event images at /uploads/events/xyz.png.
app.UseStaticFiles();

// CORS must run before authentication so browser "preflight" (OPTIONS) requests,
// which carry no token, get their CORS answer instead of a 401.
app.UseCors(WebCorsPolicy);

// Order matters: first find out WHO the user is, then check WHAT they may do.
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// Live update endpoints (SignalR hubs).
app.MapHub<EventsHub>("/hubs/events");
app.MapHub<CheckInsHub>("/hubs/checkins");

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
