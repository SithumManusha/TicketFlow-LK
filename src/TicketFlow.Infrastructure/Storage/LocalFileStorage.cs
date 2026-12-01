using Microsoft.AspNetCore.Hosting;
using TicketFlow.Application.Abstractions;

namespace TicketFlow.Infrastructure.Storage;

/// <summary>
/// Saves files under the API's wwwroot/uploads folder. UseStaticFiles() in
/// Program.cs serves them, so "/uploads/events/abc.png" opens in a browser.
/// Fine for development and a single server; swap for cloud storage later.
/// </summary>
public sealed class LocalFileStorage : IFileStorage
{
    private const string UploadsUrlPrefix = "/uploads/";

    private readonly string _uploadsRoot;

    public LocalFileStorage(IWebHostEnvironment environment)
    {
        // WebRootPath is null if the wwwroot folder didn't exist at startup, so fall back.
        var webRoot = environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot");
        _uploadsRoot = Path.GetFullPath(Path.Combine(webRoot, "uploads"));
    }

    public async Task<string> SaveAsync(Stream content, string folder, string fileName, CancellationToken cancellationToken = default)
    {
        // Only allow simple names (we generate them ourselves as GUIDs anyway).
        if (fileName != Path.GetFileName(fileName) || folder.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException("Invalid file or folder name.");
        }

        var directory = Path.Combine(_uploadsRoot, folder);
        Directory.CreateDirectory(directory);

        var fullPath = Path.Combine(directory, fileName);

        // FileMode.CreateNew: never overwrite an existing file by accident.
        await using (var file = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write))
        {
            await content.CopyToAsync(file, cancellationToken);
        }

        return $"{UploadsUrlPrefix}{folder}/{fileName}";
    }

    public Task DeleteAsync(string relativeUrl, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(relativeUrl) || !relativeUrl.StartsWith(UploadsUrlPrefix, StringComparison.Ordinal))
        {
            return Task.CompletedTask; // not one of our uploads (e.g. an external URL)
        }

        var relativePath = relativeUrl[UploadsUrlPrefix.Length..].Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.GetFullPath(Path.Combine(_uploadsRoot, relativePath));

        // Safety: never delete anything outside the uploads folder (e.g. "../../appsettings.json").
        if (fullPath.StartsWith(_uploadsRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            && File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }

        return Task.CompletedTask;
    }
}
