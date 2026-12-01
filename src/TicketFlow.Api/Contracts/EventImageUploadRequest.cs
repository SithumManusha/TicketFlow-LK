namespace TicketFlow.Api.Contracts;

/// <summary>
/// Multipart form for uploading an event cover image. Wrapping the IFormFile in a
/// class (bound with [FromForm]) lets Swagger show a proper "choose file" button.
/// IFormFile is an ASP.NET Core type, so this class lives in the Api project,
/// not in Application.
/// </summary>
public sealed class EventImageUploadRequest
{
    /// <summary>JPG, PNG or WebP image, max 2 MB.</summary>
    public IFormFile File { get; init; } = default!;
}
