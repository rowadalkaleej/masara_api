using System.Threading.Channels;
using BuildingBlocks.Email;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Identity.Infrastructure.Users;

/// <summary>
/// Emails sent after the request has answered, so talking to the mail server never slows or fails a
/// command (and forgot-password takes the same time for a known address and an unknown one).
/// </summary>
internal sealed class BackgroundEmails
{
    private readonly Channel<EmailMessage> queue = Channel.CreateBounded<EmailMessage>(
        new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    public void Enqueue(EmailMessage message) => queue.Writer.TryWrite(message);

    internal ChannelReader<EmailMessage> Reader => queue.Reader;
}

internal sealed partial class BackgroundEmailSender(BackgroundEmails emails, IEmailSender sender, ILogger<BackgroundEmailSender> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (EmailMessage message in emails.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await sender.SendAsync(message, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogSendFailed(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "A background email could not be sent.")]
    private static partial void LogSendFailed(ILogger logger, Exception ex);
}
