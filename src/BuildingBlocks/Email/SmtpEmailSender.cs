using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace BuildingBlocks.Email;

/// <summary>SMTP settings, from <c>Email:Smtp:*</c>. The password comes from user-secrets or the
/// environment, never from a committed appsettings file.</summary>
public sealed record SmtpSettings(
    string Host,
    int Port,
    bool UseStartTls,
    string? UserName,
    string? Password,
    string FromAddress,
    string FromName);

/// <summary>Sends through an SMTP server (Mailpit locally, the school's provider in production).</summary>
public sealed class SmtpEmailSender(SmtpSettings settings) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        using MimeMessage mime = new();
        mime.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;
        mime.Body = new BodyBuilder { HtmlBody = message.HtmlBody, TextBody = message.TextBody }.ToMessageBody();

        using SmtpClient client = new();
        await client.ConnectAsync(
            settings.Host,
            settings.Port,
            settings.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.None,
            ct);
        if (!string.IsNullOrEmpty(settings.UserName))
        {
            await client.AuthenticateAsync(settings.UserName, settings.Password ?? string.Empty, ct);
        }

        await client.SendAsync(mime, ct);
        await client.DisconnectAsync(quit: true, ct);
    }
}
