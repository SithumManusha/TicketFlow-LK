namespace TicketFlow.Application.Abstractions;

/// <summary>
/// Stores uploaded files. Today: LocalFileStorage (wwwroot on this machine).
/// Later: an Azure Blob / S3 implementation can replace it without touching
/// any business code, because everything depends on this interface only.
/// </summary>
public interface IFileStorage
{
    /// <summary>
    /// Saves the content under the given folder with the given file name and
    /// returns the public relative URL, e.g. "/uploads/events/abc.png".
    /// </summary>
    Task<string> SaveAsync(Stream content, string folder, string fileName, CancellationToken cancellationToken = default);

    /// <summary>Deletes a file previously returned by SaveAsync. Does nothing if it's already gone.</summary>
    Task DeleteAsync(string relativeUrl, CancellationToken cancellationToken = default);
}
