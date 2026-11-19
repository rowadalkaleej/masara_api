using Microsoft.Extensions.Logging;

namespace BuildingBlocks.Email;

/// <summary>
/// Used when no SMTP server is configured. Logs the recipient and subject only: bodies can hold
/// single-use links, which must not end up in logs. Tests replace <see cref="IEmailSender"/> with a
/// capturing fake to read those links.
/// </summary>
public sealed partial class LoggingEmailSender(ILogger<LoggingEmailSender> logger) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        LogEmailNotSent(logger, message.To, message.Subject);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No SMTP server configured; email to {To} with subject '{Subject}' was not sent.")]
    private static partial void LogEmailNotSent(ILogger logger, string to, string subject);
}
