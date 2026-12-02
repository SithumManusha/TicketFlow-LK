namespace TicketFlow.Application.Abstractions;

/// <summary>A file attached to an email, e.g. the tickets PDF.</summary>
public sealed record EmailAttachment(string FileName, string ContentType, byte[] Content);

/// <summary>
/// Sends an email. The Application layer only knows this interface; the real
/// SMTP code (MailKit) is in Infrastructure, so it can be replaced (e.g. with
/// SendGrid) or faked in tests without changing any business code.
/// </summary>
public interface IEmailSender
{
    Task SendAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken = default);

    /// <summary>Same, with files attached (tickets PDF).</summary>
    Task SendAsync(string to, string subject, string htmlBody, IReadOnlyList<EmailAttachment> attachments, CancellationToken cancellationToken = default);
}
