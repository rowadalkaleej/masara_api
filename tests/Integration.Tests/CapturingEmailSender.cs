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

    /// <summary>Waits for a background email (every set-password link) to <paramref name="to"/>, then returns its token.</summary>
    public async Task<string> WaitForTokenAsync(string to, int expectedCount = 1)
    {
        for (int i = 0; i < 100 && sent.Count(m => string.Equals(m.To, to, StringComparison.OrdinalIgnoreCase)) < expectedCount; i++)
        {
            await Task.Delay(50);
        }

        return LastTokenFor(to);
    }

    [GeneratedRegex(@"[?&]token=([^&\s]+)")]
    private static partial Regex TokenPattern();
}
