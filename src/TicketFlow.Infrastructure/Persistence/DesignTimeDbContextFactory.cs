using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace TicketFlow.Infrastructure.Persistence;

/// <summary>
/// Used ONLY by the EF Core command-line tools ("dotnet ef migrations add / database
/// update / migrations bundle"), never by the running app.
///
/// Without it, the tools start the whole API (Program.cs) just to get a DbContext,
/// which fails wherever the API's secrets aren't available (e.g. while building the
/// Docker image). With it, the tools only need a connection string:
///  - locally: from the API's user-secrets (same as before);
///  - anywhere: from the ConnectionStrings__Default environment variable;
///  - otherwise a placeholder, which is fine for "migrations add" and "bundle"
///    (they don't connect; the bundle gets the real one with --connection).
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    // The API project's UserSecretsId (not a secret: it's just the folder name of the secrets file).
    private const string ApiUserSecretsId = "88221d09-ca97-42da-aa2f-019a097061fb";

    public AppDbContext CreateDbContext(string[] args)
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets(ApiUserSecretsId)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = configuration.GetConnectionString("Default")
            ?? "Host=localhost;Database=ticketflow_design_time;Username=postgres;Password=not-used";

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new AppDbContext(options);
    }
}
