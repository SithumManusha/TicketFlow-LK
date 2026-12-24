using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TicketFlow.Application.CheckIns;
using TicketFlow.Infrastructure.CheckIns;
using TicketFlow.Infrastructure.Jobs;
using TicketFlow.Infrastructure.Realtime;
using TicketFlow.Application.Abstractions;
using TicketFlow.Application.Auth;
using TicketFlow.Application.Bookings;
using TicketFlow.Infrastructure.Bookings;
using TicketFlow.Application.Categories;
using TicketFlow.Application.Events;
using TicketFlow.Infrastructure.Categories;
using TicketFlow.Infrastructure.Events;
using TicketFlow.Application.Organizers;
using TicketFlow.Application.Payments;
using TicketFlow.Infrastructure.Email;
using TicketFlow.Infrastructure.Identity;
using TicketFlow.Infrastructure.Organizers;
using TicketFlow.Infrastructure.Payments;
using TicketFlow.Infrastructure.Storage;
using TicketFlow.Infrastructure.Tickets;
using TicketFlow.Application.Tickets;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.Infrastructure.Caching;

namespace TicketFlow.Infrastructure;

/// <summary>
/// One place to register everything the Infrastructure layer provides.
/// The API calls builder.Services.AddInfrastructure(builder.Configuration)
/// so Program.cs does not need to know about EF Core, Npgsql or Identity details.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // Read "ConnectionStrings:Default". In development this comes from
        // user-secrets (never from appsettings.json, so the password is not in git).
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Connection string 'Default' is not configured.");

        // Register AppDbContext to use PostgreSQL. A new context is created per HTTP request.
        services.AddCaching(configuration);
        services.AddDbContext<AppDbContext>((sp, options) => options
            .UseNpgsql(connectionString)
            // Bumps the catalog cache version whenever an event/ticket type/category is saved.
            .AddInterceptors(sp.GetRequiredService<Caching.CatalogChangeInterceptor>()));

        // ASP.NET Core Identity: user + role management, password hashing, lockout.
        // AddIdentityCore (not AddIdentity) because we use JWTs, not cookies.
        services
            .AddIdentityCore<ApplicationUser>(options =>
            {
                // Password rules
                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireNonAlphanumeric = false;

                // One account per email address
                options.User.RequireUniqueEmail = true;

                // Users must click the link in the confirmation email before logging in
                // (checked in AuthService.LoginAsync).
                options.SignIn.RequireConfirmedEmail = true;

                // Lock the account for 5 minutes after 5 wrong passwords
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>()
            // Token providers create the signed tokens used in email-confirmation
            // (and later password-reset) links.
            .AddDefaultTokenProviders();

        // The token providers above sign tokens with ASP.NET Core Data Protection.
        // Keys live in the database: a free host wipes its disk on restart, and without the
        // same keys every confirmation link already sent would stop working.
        services.AddDataProtection()
            .SetApplicationName("TicketFlow")
            .PersistKeysToDbContext<AppDbContext>();

        // JWT settings from the "Jwt" config section (Key comes from user-secrets).
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));

        // SMTP settings from the "Email" config section (Mailpit in development).
        services.Configure<EmailOptions>(configuration.GetSection(EmailOptions.SectionName));

        // Our own services. Scoped = one instance per HTTP request.
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IOrganizerService, OrganizerService>();
        services.AddScoped<ICategoryService, CategoryService>();
        services.AddScoped<IOrganizerEventService, OrganizerEventService>();
        // The public catalogue: the real service, wrapped by the cache when caching is on.
        services.AddScoped<EventCatalogService>();
        if (configuration.GetValue("Caching:Enabled", true))
        {
            services.AddScoped<IEventCatalogService, Caching.CachedEventCatalogService>();
        }
        else
        {
            services.AddScoped<IEventCatalogService>(sp => sp.GetRequiredService<EventCatalogService>());
        }
        services.AddScoped<IOrganizerReportService, OrganizerReportService>();
        services.AddScoped<IBookingService, BookingService>();
        services.AddScoped<TicketFlow.Application.Promotions.IPromoCodeService, Promotions.PromoCodeService>();
        services.AddScoped<TicketFlow.Application.Waitlist.IWaitlistService, Waitlist.WaitlistService>();

        // Payments: Stripe settings ("Stripe" section; keys only in user-secrets / env vars).
        // Singleton: the Stripe client is thread-safe and reuses HTTP connections.
        services.Configure<StripeOptions>(configuration.GetSection(StripeOptions.SectionName));
        services.AddSingleton<IPaymentGateway, StripePaymentGateway>();
        services.AddScoped<IPaymentWebhookProcessor, StripeWebhookProcessor>();

        // Tickets: HMAC-signed QR payloads ("Qr" section; SigningKey only in user-secrets / env vars).
        services.Configure<QrOptions>(configuration.GetSection(QrOptions.SectionName));
        services.AddSingleton<IQrSigner, HmacQrSigner>();
        services.AddSingleton<IQrCodeRenderer, QrCoderPngRenderer>();
        services.AddScoped<ITicketService, TicketService>();

        // Gate check-in.
        services.AddScoped<ICheckInService, CheckInService>();
        services.AddScoped<IOfflineCheckInService, OfflineCheckInService>();

        // Live updates: "do nothing" by default. The API replaces this with SignalR.
        // TryAdd = only if nobody registered one already.
        services.TryAddSingleton<IRealtimeNotifier, NullRealtimeNotifier>();
        services.AddScoped<SeatAvailabilityPublisher>();

        // Background jobs (Hangfire): hold expiry, ticket emails with PDF, reminders.
        services.AddBackgroundJobs(configuration, connectionString);

        // File uploads go to wwwroot/uploads for now (swap for cloud storage later).
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        services.AddScoped<IEmailSender, SmtpEmailSender>();

        return services;
    }
}
