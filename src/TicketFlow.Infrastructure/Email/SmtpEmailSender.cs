using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using TicketFlow.Application.Abstractions;

namespace TicketFlow.Infrastructure.Email;

/// <summary>
/// Sends email over SMTP using MailKit (the library Microsoft recommends instead
/// of the old System.Net.Mail.SmtpClient).
/// </summary>
public sealed class SmtpEmailSender : IEmailSender
{
    private readonly EmailOptions _options;

    public SmtpEmailSender(IOptions<EmailOptions> options)
    {
        _options = options.Value;
    }

    public Task SendAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken = default) =>
        SendAsync(to, subject, htmlBody, Array.Empty<EmailAttachment>(), cancellationToken);

    public async Task SendAsync(string to, string subject, string htmlBody, IReadOnlyList<EmailAttachment> attachments, CancellationToken cancellationToken = default)
    {
        // 1. Build the message (MimeMessage = an email with headers + body + attachments).
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(_options.FromName, _options.FromAddress));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;

        var body = new BodyBuilder { HtmlBody = htmlBody };
        foreach (var attachment in attachments)
        {
            body.Attachments.Add(attachment.FileName, attachment.Content, ContentType.Parse(attachment.ContentType));
        }
        message.Body = body.ToMessageBody();

        // 2. Connect, send, disconnect. "Auto" uses TLS only if the server offers it
        //    (Mailpit does not, which is fine for local development).
        using var client = new SmtpClient();
        // With a login, insist on TLS so the password is never sent in plain text.
        var username = _options.Username;
        var hasLogin = !string.IsNullOrWhiteSpace(username);
        var security = hasLogin && _options.Port != 465 ? SecureSocketOptions.StartTls : SecureSocketOptions.Auto;
        await client.ConnectAsync(_options.Host, _options.Port, security, cancellationToken);
        if (hasLogin)
        {
            await client.AuthenticateAsync(username!, _options.Password ?? string.Empty, cancellationToken);
        }

        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(quit: true, cancellationToken);
    }
}
