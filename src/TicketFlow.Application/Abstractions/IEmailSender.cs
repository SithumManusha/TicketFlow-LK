namespace TicketFlow.Application.Abstractions;

/// <summary>
/// Sends an email. The Application layer only knows this interface; the real
/// SMTP code (MailKit) is in Infrastructure, so it can be replaced (e.g. with
/// SendGrid) or faked in tests without changing any business code.
/// </summary>
public interface IEmailSender
{
    Task SendAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken = default);
}
