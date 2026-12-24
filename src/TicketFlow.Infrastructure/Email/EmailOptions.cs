namespace TicketFlow.Infrastructure.Email;

/// <summary>
/// SMTP settings bound from the "Email" configuration section.
/// In development they point at Mailpit (localhost:1025), which catches every
/// email so you can read it at http://localhost:8025 instead of really sending it.
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    /// <summary>SMTP server host name.</summary>
    public string Host { get; set; } = "localhost";

    /// <summary>SMTP server port (Mailpit uses 1025).</summary>
    public int Port { get; set; } = 1025;

    /// <summary>SMTP login (optional). Mailpit needs none; real providers do.</summary>
    public string? Username { get; set; }

    /// <summary>SMTP password or key. A SECRET: environment variable or user-secrets only.</summary>
    public string? Password { get; set; }

    /// <summary>The "From" address on every email.</summary>
    public string FromAddress { get; set; } = "no-reply@ticketflow.lk";

    /// <summary>The "From" display name.</summary>
    public string FromName { get; set; } = "TicketFlow LK";

    /// <summary>Public base URL of the API, used to build links inside emails (e.g. the confirm-email link).</summary>
    public string ApiBaseUrl { get; set; } = "http://localhost:5107";

    /// <summary>Public base URL of the React app, for links to pages (e.g. "pay for your waitlist offer").</summary>
    public string WebBaseUrl { get; set; } = "http://localhost:5173";
}
