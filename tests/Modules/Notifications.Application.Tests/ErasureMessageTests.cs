using System.Globalization;
using Microsoft.Extensions.Logging;
using Notifications.Application.Features;
using Notifications.Domain;
using Notifications.Infrastructure.Seeding;
using Notifications.Infrastructure.Sending;
using Students.Contracts.Erasure;

namespace Notifications.Application.Tests;

/// <summary>What the person who asked for an erasure is told, how often it is tried, and that the text is written nowhere.</summary>
public sealed class ErasureMessageTests
{
    private const string Phone = "+966591234577";

    private static ErasureMessageContent Message(
        ErasureMessageKind kind, string contact = Phone, ErasureRefusalReason? refusal = null, string? extension = null, bool medicalKept = false, string? until = null) =>
        new(Guid.NewGuid(), kind, contact, Day("2026-12-28"), Day("2027-02-06"), refusal, extension, medicalKept, until is null ? null : Day(until),
            kind == ErasureMessageKind.Approved ? Day("2027-03-28") : null);

    private static DateOnly Day(string day) => DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string BodyOf(ErasureMessageContent message) =>
        ErasureMessageText.Of(message, TemplateSeeder.OutsideDefaultOf(ErasureMessageText.KeyOf(message), ErasureMessageText.ChannelOf(message))).Body;

    // ---- the text

    [Fact]
    public void AnApproval_SaysUntilWhenTheMedicalRecordsAreKeptAndWhy_AndWhenTheLastBackupIsGone()
    {
        string kept = BodyOf(Message(ErasureMessageKind.Approved, medicalKept: true, until: "2036-06-30"));
        Assert.Contains("kept until 2036-06-30, because the law sets a period", kept, StringComparison.Ordinal);
        Assert.Contains("حتى 2036-06-30", kept, StringComparison.Ordinal);
        Assert.Contains("a day that is not set yet", BodyOf(Message(ErasureMessageKind.Approved, medicalKept: true)), StringComparison.Ordinal);

        string all = BodyOf(Message(ErasureMessageKind.Approved));
        Assert.DoesNotContain("medical", all, StringComparison.Ordinal);
        Assert.All([kept, all], text => Assert.Contains("Backups that still hold the erased data are deleted by 2027-03-28 at the latest.", text, StringComparison.Ordinal));
        Assert.All([kept, all], text => Assert.Contains("نسخة احتياطية ما زالت تحتوي على البيانات المحذوفة في موعد أقصاه 2027-03-28.", text, StringComparison.Ordinal));
    }

    [Fact]
    public void AnExtension_SaysTheReasonAndTheNewDay()
    {
        string text = BodyOf(Message(ErasureMessageKind.Extended, extension: "ننتظر رد فرع آخر"));
        Assert.Contains("ننتظر رد فرع آخر", text, StringComparison.Ordinal);
        Assert.Contains("by 2027-02-06 at the latest", text, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryReasonForARefusal_HasATextOfItsOwn_AndANewOneIsSentAllTheSame()
    {
        string unknown = BodyOf(Message(ErasureMessageKind.Refused, refusal: (ErasureRefusalReason)99));
        Assert.Contains("ask the administration of the school", unknown, StringComparison.Ordinal);

        string[] known = [.. Enum.GetValues<ErasureRefusalReason>().Select(r => BodyOf(Message(ErasureMessageKind.Refused, refusal: r)))];
        Assert.Equal(known.Length, known.Append(unknown).Distinct().Count() - 1);
    }

    [Fact]
    public void NoPlaceholderIsLeft()
    {
        ErasureMessageContent[] messages =
        [
            Message(ErasureMessageKind.Extended, extension: "x"), Message(ErasureMessageKind.Refused, refusal: ErasureRefusalReason.CourtCase),
            Message(ErasureMessageKind.Approved), Message(ErasureMessageKind.Approved, medicalKept: true), Message(ErasureMessageKind.Approved, "a@b.test"),
        ];
        Assert.All(messages, m => Assert.DoesNotContain("{", BodyOf(m), StringComparison.Ordinal));
        Assert.Equal((Channel.Sms, Channel.Email), (ErasureMessageText.ChannelOf(messages[0]), ErasureMessageText.ChannelOf(messages[4])));
    }

    // ---- sending

    [Fact]
    public async Task AProviderThatDoesNotAnswerInTime_HasFailed_AndTheTriesEnd()
    {
        Provider provider = new(_ => throw new TaskCanceledException("The provider took too long."));
        Assert.False(await SendAsync(provider, CancellationToken.None));
        Assert.Equal(Delivery.MaxAttempts, provider.Calls);
    }

    [Fact]
    public async Task ASecondTry_IsEnough()
    {
        Provider provider = new(call => call == 1 ? throw new HttpRequestException("down") : "id");
        Assert.True(await SendAsync(provider, CancellationToken.None));
        Assert.Equal(2, provider.Calls);
    }

    /// <summary>The message is not finished then: the event is delivered again.</summary>
    [Fact]
    public async Task AHostThatStops_IsNoFailure()
    {
        using CancellationTokenSource stopping = new();
        Provider provider = new(_ =>
        {
            stopping.Cancel();
            throw new OperationCanceledException(stopping.Token);
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SendAsync(provider, stopping.Token));
        Assert.Equal(1, provider.Calls);
    }

    [Fact]
    public async Task TheTextIsPrivate_AndTheConsoleDoesNotWriteIt()
    {
        Lines log = new();
        ConsoleSender console = new(log);
        await PrivateSending.TrySendAsync(console, Channel.Sms, Phone, ("SUBJECT", "ننتظر رد فرع آخر"), (_, _) => { }, CancellationToken.None);
        string line = Assert.Single(log.Written);
        Assert.StartsWith("[notifications:console] Sms to +9665", line, StringComparison.Ordinal);
        Assert.All(["SUBJECT", "ننتظر", Phone], secret => Assert.DoesNotContain(secret, line, StringComparison.Ordinal));

        await console.SendAsync(Channel.Sms, Phone, "Code", "123456", isPrivate: false, CancellationToken.None);
        Assert.Contains("123456", log.Written[^1], StringComparison.Ordinal);
    }

    private static Task<bool> SendAsync(IChannelSender sender, CancellationToken ct) =>
        PrivateSending.TrySendAsync(sender, Channel.Sms, Phone, ("s", "b"), (_, _) => { }, ct);

    private sealed class Provider(Func<int, string?> answer) : IChannelSender
    {
        public int Calls { get; private set; }

        public bool Handles(Channel channel) => true;

        public Task<string?> SendAsync(Channel channel, string destination, string subject, string body, bool isPrivate, CancellationToken ct)
        {
            Assert.True(isPrivate);
            return Task.FromResult(answer(++Calls));
        }
    }

    private sealed class Lines : ILogger<ConsoleSender>
    {
        public List<string> Written { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Written.Add(formatter(state, exception));
    }
}
