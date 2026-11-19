using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using BuildingBlocks.Email;

namespace Integration.Tests;

/// <summary>Keeps every email the host sends, so tests can follow invitation and reset links.</summary>
public sealed partial class CapturingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> sent = new();

    public IReadOnlyList<EmailMessage> Sent => [.. sent];

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        sent.Enqueue(message);
        return Task.CompletedTask;
    }

    public void Clear() => sent.Clear();

    /// <summary>The token of the last set-password link sent to <paramref name="to"/>.</summary>
    public string LastTokenFor(string to)
    {
        EmailMessage message = sent.Last(m => string.Equals(m.To, to, StringComparison.OrdinalIgnoreCase));
        return WebUtility.UrlDecode(TokenPattern().Match(message.TextBody).Groups[1].Value);
    }

    [GeneratedRegex(@"[?&]token=([^&\s]+)")]
    private static partial Regex TokenPattern();
}
