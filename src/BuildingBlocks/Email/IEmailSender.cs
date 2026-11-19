namespace BuildingBlocks.Email;

/// <summary>An email to one recipient. Bodies are already rendered (and localized) by the caller.</summary>
public sealed record EmailMessage(string To, string Subject, string HtmlBody, string TextBody);

/// <summary>
/// Sends transactional email (invitations, password resets). Implementations: <see cref="SmtpEmailSender"/>
/// when <c>Email:Smtp:Host</c> is configured, otherwise <see cref="LoggingEmailSender"/>, which only logs
/// that a message would have been sent (development and tests).
/// </summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}
