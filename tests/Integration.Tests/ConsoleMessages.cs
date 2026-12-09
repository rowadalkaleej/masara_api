using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace Integration.Tests;

/// <summary>
/// Captures what the Notifications console sender writes (students plan H1: until an SMS provider is subscribed,
/// messages and one-time codes go to the console log), so tests read a code the way a developer would.
/// </summary>
public sealed partial class ConsoleMessages : ILoggerProvider
{
    private readonly ConcurrentQueue<string> lines = new();

    public IReadOnlyList<string> Lines => [.. lines];

    public void Clear() => lines.Clear();

    /// <summary>The code of the last SMS to the phone (masked in the log: matched by its last two digits).</summary>
    public async Task<string> WaitForCodeAsync(string lastTwoDigits)
    {
        for (int i = 0; i < 100; i++)
        {
            string? line = lines.LastOrDefault(l => l.Contains($"Sms to ", StringComparison.Ordinal) && l.Contains(lastTwoDigits + " |", StringComparison.Ordinal)
                && CodePattern().IsMatch(l));
            if (line is not null)
            {
                return CodePattern().Match(line).Groups[1].Value;
            }

            await Task.Delay(50);
        }

        throw new InvalidOperationException("No code was written for " + lastTwoDigits + ". Lines: " + string.Join(" || ", lines));
    }

    public ILogger CreateLogger(string categoryName) =>
        categoryName.EndsWith("ConsoleSender", StringComparison.Ordinal) ? new Sink(lines) : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

    public void Dispose()
    {
    }

    [GeneratedRegex(@"\b(\d{6})\b")]
    private static partial Regex CodePattern();

    private sealed class Sink(ConcurrentQueue<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            lines.Enqueue(formatter(state, exception).Replace("\"", string.Empty, StringComparison.Ordinal));
    }
}
