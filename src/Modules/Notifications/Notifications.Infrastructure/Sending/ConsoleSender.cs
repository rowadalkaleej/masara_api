using Microsoft.Extensions.Logging;
using Notifications.Domain;
using SharedKernel.People;

namespace Notifications.Infrastructure.Sending;

/// <summary>A channel adapter (SMS, email, WhatsApp). A real provider is another implementation, chosen by
/// configuration, with no change elsewhere.</summary>
internal interface IChannelSender
{
    bool Handles(Channel channel);

    /// <summary>Sends the message; returns the provider's message id.</summary>
    Task<string?> SendAsync(Channel channel, string destination, string subject, string body, CancellationToken ct);
}

/// <summary>
/// The only adapter until the school subscribes with an SMS and WhatsApp provider (lotfi, H1/H2): it writes the
/// channel, the masked destination and the full text (including any one-time code) to the console log, and the
/// delivery counts as sent. Notification emails go here too; invitations and password resets keep the real
/// <c>IEmailSender</c>.
/// </summary>
internal sealed partial class ConsoleSender(ILogger<ConsoleSender> logger) : IChannelSender
{
    public bool Handles(Channel channel) => channel is Channel.Sms or Channel.Email or Channel.WhatsApp;

    public Task<string?> SendAsync(Channel channel, string destination, string subject, string body, CancellationToken ct)
    {
        string masked = channel == Channel.Email ? MaskEmail(destination) : PhoneNumbers.Mask(destination);
        Log(logger, channel, masked, subject, body);
        return Task.FromResult<string?>("console");
    }

    private static string MaskEmail(string email)
    {
        int at = email.IndexOf('@', StringComparison.Ordinal);
        return at <= 1 ? "***" + email[Math.Max(at, 0)..] : email[0] + "***" + email[at..];
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "[notifications:console] {Channel} to {Destination} | {Subject} | {Body}")]
    private static partial void Log(ILogger logger, Channel channel, string destination, string subject, string body);
}
