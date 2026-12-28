using System.Globalization;
using BuildingBlocks.Events;
using BuildingBlocks.Outbox;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Notifications.Contracts;
using Notifications.Domain;
using Notifications.Infrastructure.Persistence;
using Notifications.Infrastructure.Sending;
using Students.Contracts.Erasure;
using K = Notifications.Contracts.NotificationTemplateKeys;

namespace Notifications.Application.Features;

/// <summary>What the person who asked for an erasure is told, in both languages.</summary>
internal static class ErasureMessageText
{
    public static Channel ChannelOf(ErasureMessageContent message) => message.Contact.Contains('@', StringComparison.Ordinal) ? Channel.Email : Channel.Sms;

    public static string KeyOf(ErasureMessageContent message) => message.Kind switch
    {
        ErasureMessageKind.Extended => K.ErasureExtended,
        ErasureMessageKind.Refused => K.ErasureRefused,
        _ => message.MedicalKept ? K.ErasureApprovedMedicalKept : K.ErasureApproved,
    };

    public static (string Subject, string Body) Of(ErasureMessageContent message, Template template)
    {
        Dictionary<string, string> data = DataOf(message);
        return (TemplateText.Render(template.TitleAr, data, true) + " / " + TemplateText.Render(template.TitleEn, data, false),
            TemplateText.Render(template.BodyAr, data, true) + " / " + TemplateText.Render(template.BodyEn, data, false));
    }

    private static Dictionary<string, string> DataOf(ErasureMessageContent message)
    {
        (string ar, string en) = message.RefusalReason is { } refusal ? TextOf(refusal) : (message.ExtensionReason ?? string.Empty, message.ExtensionReason ?? string.Empty);
        return new Dictionary<string, string>
        {
            ["requested"] = Text(message.RequestedOn),
            ["due"] = Text(message.DueOn),
            ["reasonAr"] = ar,
            ["reasonEn"] = en,
            ["untilAr"] = message.MedicalKeptUntil is null ? "يوم لم يُحدد بعد" : Text(message.MedicalKeptUntil),
            ["untilEn"] = message.MedicalKeptUntil is null ? "a day that is not set yet" : Text(message.MedicalKeptUntil),
            ["backupDay"] = Text(message.BackupExpiresOn),
        };
    }

    /// <summary>A reason that has no text here yet sends the person to the school: the answer still arrives.</summary>
    private static (string Ar, string En) TextOf(ErasureRefusalReason reason) => reason switch
    {
        ErasureRefusalReason.StillEnrolled => ("الطالب ما زال مسجلًا في المدرسة", "the student is still enrolled"),
        ErasureRefusalReason.LawSetsPeriod => ("النظام يحدد مدة لحفظ هذه البيانات", "the law sets a period for keeping this data"),
        ErasureRefusalReason.CourtCase => ("هناك قضية منظورة أمام القضاء", "a court case is open"),
        ErasureRefusalReason.RepeatedWithoutCause => ("تكرر الطلب دون مبرر", "the request was repeated without cause"),
        ErasureRefusalReason.UnusualEffort => ("يتطلب تنفيذ الطلب جهدًا غير عادي", "the request takes unusual effort"),
        _ => ("تجدونه لدى إدارة المدرسة", "ask the administration of the school"),
    };

    private static string Text(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
}

internal static class PrivateSending
{
    /// <summary>Whether the message left, after at most <see cref="Delivery.MaxAttempts"/> tries. A provider that does not answer in time has failed like any other: only
    /// the end of <paramref name="ct"/> ends the tries.</summary>
    public static async Task<bool> TrySendAsync(
        IChannelSender sender, Channel channel, string destination, (string Subject, string Body) text, Action<int, Exception> failed, CancellationToken ct)
    {
        for (int attempt = 1; attempt <= Delivery.MaxAttempts; attempt++)
        {
            try
            {
                await sender.SendAsync(channel, destination, text.Subject, text.Body, isPrivate: true, ct);
                return true;
            }
            catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
            {
                failed(attempt, ex);
            }
        }

        return false;
    }
}

/// <summary>
/// Tells the person who asked for an erasure, by SMS or e-mail. Like a one-time code it goes to somebody who may have no account, and
/// nothing of it is stored here: the contact stays in the Students module, which forgets it once this says that the message left or finally failed.
/// </summary>
internal sealed partial class ErasureMessageNotification(
    IErasureMessages messages, NotificationsDbContext db, IEnumerable<IChannelSender> senders, TimeProvider clock, ILogger<ErasureMessageNotification> logger)
    : IIntegrationEventHandler<ErasureMessageReady>
{
    public async Task HandleAsync(ErasureMessageReady e, CancellationToken ct)
    {
        if ((await messages.GetManyAsync([e.MessageId], ct)).SingleOrDefault() is not { } message)
        {
            return;
        }

        Channel channel = ErasureMessageText.ChannelOf(message);
        string key = ErasureMessageText.KeyOf(message);
        // Whoever decided chose that the person is told, so a template that was switched off does not stop it.
        Template? template = await db.Templates.AsNoTracking().SingleOrDefaultAsync(t => t.Key == key && t.Channel == channel, ct);
        // Not the exception itself: a provider can repeat the number in it.
        bool sent = template is not null && senders.FirstOrDefault(s => s.Handles(channel)) is { } sender
            && await PrivateSending.TrySendAsync(sender, channel, message.Contact, ErasureMessageText.Of(message, template),
                (attempt, ex) => LogFailed(logger, message.Id, attempt, ex.GetType().Name), ct);
        db.Outbox().Enqueue(new ErasureMessageFinished(Guid.CreateVersion7(), clock.GetUtcNow(), message.Id, sent));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sending erasure message {MessageId} failed on attempt {Attempt}: {Problem}")]
    private static partial void LogFailed(ILogger logger, Guid messageId, int attempt, string problem);
}

/// <summary>Tells the Organization Administrators once a year. It names nobody: they read the list where the link leads.</summary>
internal sealed class ErasurePeriodsEndedNotification(IUserDirectory users, INotificationSender sender) : IIntegrationEventHandler<ErasurePeriodsEnded>
{
    public async Task HandleAsync(ErasurePeriodsEnded e, CancellationToken ct) =>
        await sender.SendInAppAsync(await users.GetOrganizationAdministratorsAsync(ct), K.ErasurePeriodsEnded,
            new Dictionary<string, string> { ["count"] = e.Students.ToString(CultureInfo.InvariantCulture) }, studentId: null, "/students/erasure?tab=ended", ct: ct);
}
