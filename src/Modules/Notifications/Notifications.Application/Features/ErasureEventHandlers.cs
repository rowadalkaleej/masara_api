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

/// <summary>
/// Tells the person who asked for an erasure, by SMS or e-mail, in both languages. Like a one-time code it goes to somebody who may have no account, and
/// nothing of it is stored here: the contact stays in the Students module, which forgets it once this says that the message left or finally failed.
/// </summary>
internal sealed partial class ErasureMessageNotification(
    IErasureMessages messages, NotificationsDbContext db, IEnumerable<IChannelSender> senders, TimeProvider clock, ILogger<ErasureMessageNotification> logger)
    : IIntegrationEventHandler<ErasureMessageReady>
{
    private static readonly Dictionary<string, (string Ar, string En)> Refusals = new(StringComparer.Ordinal)
    {
        ["StillEnrolled"] = ("الطالب ما زال مسجلًا في المدرسة", "the student is still enrolled"),
        ["LawSetsPeriod"] = ("النظام يحدد مدة لحفظ هذه البيانات", "the law sets a period for keeping this data"),
        ["CourtCase"] = ("هناك قضية منظورة أمام القضاء", "a court case is open"),
        ["RepeatedWithoutCause"] = ("تكرر الطلب دون مبرر", "the request was repeated without cause"),
        ["UnusualEffort"] = ("يتطلب تنفيذ الطلب جهدًا غير عادي", "the request takes unusual effort"),
    };

    public async Task HandleAsync(ErasureMessageReady e, CancellationToken ct)
    {
        if ((await messages.GetManyAsync([e.MessageId], ct)).SingleOrDefault() is not { } message)
        {
            return;
        }

        bool sent = await TrySendAsync(message, ct);
        db.Outbox().Enqueue(new ErasureMessageFinished(Guid.CreateVersion7(), clock.GetUtcNow(), message.Id, sent));
    }

    private async Task<bool> TrySendAsync(ErasureMessageContent message, CancellationToken ct)
    {
        Channel channel = message.Contact.Contains('@', StringComparison.Ordinal) ? Channel.Email : Channel.Sms;
        string key = message.Kind switch
        {
            ErasureMessageKind.Extended => K.ErasureExtended,
            ErasureMessageKind.Refused => K.ErasureRefused,
            _ => message.MedicalKept ? K.ErasureApprovedMedicalKept : K.ErasureApproved,
        };
        // Whoever decided chose that the person is told, so a template that was switched off does not stop it.
        if (await db.Templates.AsNoTracking().SingleOrDefaultAsync(t => t.Key == key && t.Channel == channel, ct) is not { } template
            || senders.FirstOrDefault(s => s.Handles(channel)) is not { } sender)
        {
            return false;
        }

        Dictionary<string, string> data = DataOf(message);
        string subject = TemplateText.Render(template.TitleAr, data, true) + " / " + TemplateText.Render(template.TitleEn, data, false);
        string body = TemplateText.Render(template.BodyAr, data, true) + " / " + TemplateText.Render(template.BodyEn, data, false);
        for (int attempt = 1; attempt <= Delivery.MaxAttempts; attempt++)
        {
            try
            {
                await sender.SendAsync(channel, message.Contact, subject, body, ct);
                return true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Not the exception itself: a provider can repeat the number in it.
                LogFailed(logger, message.Id, attempt, ex.GetType().Name);
            }
        }

        return false;
    }

    private static Dictionary<string, string> DataOf(ErasureMessageContent message)
    {
        (string ar, string en) = message.RefusalReason is { } refusal ? Refusals[refusal] : (message.ExtensionReason ?? string.Empty, message.ExtensionReason ?? string.Empty);
        return new Dictionary<string, string>
        {
            ["requested"] = Text(message.RequestedOn),
            ["due"] = Text(message.DueOn),
            ["reasonAr"] = ar,
            ["reasonEn"] = en,
            ["untilAr"] = message.MedicalKeptUntil is null ? "يوم لم يُحدد بعد" : Text(message.MedicalKeptUntil),
            ["untilEn"] = message.MedicalKeptUntil is null ? "a day that is not set yet" : Text(message.MedicalKeptUntil),
            ["backup"] = Text(message.BackupExpiresOn),
        };
    }

    private static string Text(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sending erasure message {MessageId} failed on attempt {Attempt}: {Problem}")]
    private static partial void LogFailed(ILogger logger, Guid messageId, int attempt, string problem);
}

/// <summary>Tells the Organization Administrators once a year. It names nobody: they read the list where the link leads.</summary>
internal sealed class ErasurePeriodsEndedNotification(IUserDirectory users, INotificationSender sender) : IIntegrationEventHandler<ErasurePeriodsEnded>
{
    public async Task HandleAsync(ErasurePeriodsEnded e, CancellationToken ct) =>
        await sender.SendInAppAsync(await users.GetOrganizationAdministratorsAsync(ct), K.ErasurePeriodsEnded,
            new Dictionary<string, string> { ["count"] = e.Students.ToString(CultureInfo.InvariantCulture) }, studentId: null, "/students/erasure", ct: ct);
}
