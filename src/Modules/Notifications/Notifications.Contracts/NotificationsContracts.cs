using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Configuration.Contracts.Settings;
using SharedKernel;

namespace Notifications.Contracts;

/// <summary>The permission codes the Notifications module owns (students plan, notifications.md).</summary>
public static class NotificationsPermissions
{
    public const string Module = "notifications";
    public const string TemplatesManage = "notifications.templates.manage";
    public const string DeliveriesView = "notifications.deliveries.view";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(TemplatesManage, PermissionLevel.Platform),
        new(DeliveriesView, PermissionLevel.Platform),
    ];
}

/// <summary>Settings of the Notifications module (H3 and the one-time code limits).</summary>
public sealed class NotificationsSettings : ISettingDefinitionProvider
{
    public const string PrimaryChannel = "notifications.primaryChannel";
    public const string OtpLength = "notifications.otp.length";
    public const string OtpTtlMinutes = "notifications.otp.ttlMinutes";
    public const string OtpMaxAttempts = "notifications.otp.maxAttempts";
    public const string OtpPerPhoneLimit = "notifications.otp.perPhoneLimit";

    public static IReadOnlyList<string> Channels { get; } = ["Sms", "Email", "WhatsApp", "None"];

    public IEnumerable<SettingDefinitionSpec> GetDefinitions() =>
    [
        SettingDefinitionSpec.Enum(PrimaryChannel, SettingCategory.Notifications, "Sms", Channels),
        SettingDefinitionSpec.Integer(OtpLength, SettingCategory.Security, 6, min: 4, max: 8),
        SettingDefinitionSpec.Integer(OtpTtlMinutes, SettingCategory.Security, 5, min: 1, max: 30),
        SettingDefinitionSpec.Integer(OtpMaxAttempts, SettingCategory.Security, 5, min: 1, max: 10),
        SettingDefinitionSpec.Integer(OtpPerPhoneLimit, SettingCategory.Security, 3, min: 1, max: 20),
    ];
}

/// <summary>Template keys, one per event that tells a parent something (F3, G1).</summary>
public static class NotificationTemplateKeys
{
    public const string ParentLinked = "students.parent_linked";
    public const string StudentRegistered = "students.registered";
    public const string StudentEnrolled = "students.enrolled";
    public const string StudentMoved = "students.moved";
    public const string StudentWithdrawn = "students.withdrawn";
    public const string StudentFileChanged = "students.file_changed";
    public const string StudentIdChanged = "students.id_changed";
    public const string TermResultPublished = "students.term_result_published";
    public const string YearResultPublished = "students.year_result_published";
    public const string OneTimeCode = "auth.one_time_code";

    /// <summary>The welcome to a new parent (F3): how to sign in with the phone.</summary>
    public const string ParentInvited = "parents.invited";

    // Diagnosis module (diagnosis plan A7).
    public const string EvaluationSectionAssigned = "diagnosis.section_assigned";
    public const string EvaluationSectionReturned = "diagnosis.section_returned";
    public const string EvaluationSubmitted = "diagnosis.evaluation_submitted";
    public const string SuspectedDiagnosisRecorded = "diagnosis.suspected_recorded";
    public const string ReevaluationDue = "diagnosis.reevaluation_due";
    public const string ParentQuestionnaire = "diagnosis.parent_questionnaire";
    public const string EvaluationShared = "diagnosis.evaluation_shared";

    public static IReadOnlyList<string> All { get; } =
    [
        ParentLinked, StudentRegistered, StudentEnrolled, StudentMoved, StudentWithdrawn, StudentFileChanged, StudentIdChanged,
        TermResultPublished, YearResultPublished, OneTimeCode, ParentInvited,
        EvaluationSectionAssigned, EvaluationSectionReturned, EvaluationSubmitted, SuspectedDiagnosisRecorded, ReevaluationDue,
        ParentQuestionnaire, EvaluationShared,
    ];
}

/// <summary>Sends a notification to users: always in-app, plus the organization's primary channel (H3). Values
/// in <paramref name="data"/> fill the template's <c>{placeholders}</c>; a value with an <c>Ar</c>/<c>En</c> pair
/// (<c>studentAr</c>, <c>studentEn</c>) is chosen by the recipient's language.</summary>
public interface INotificationSender
{
    Task SendAsync(IReadOnlyCollection<Guid> userIds, string templateKey, IReadOnlyDictionary<string, string> data, Guid? studentId, string? link,
        CancellationToken ct = default);
}

public static class NotificationsErrors
{
    public static readonly Error CodeRateLimited = Error.Conflict("notifications.codes.rate_limited", "Too many codes were sent to this phone. Try again later.");
    public static readonly Error PhoneInvalid = Error.BadRequest("notifications.codes.phone_invalid", "Enter a valid phone number.");
    public static readonly Error NotificationNotFound = Error.NotFound("notifications.not_found", "The notification was not found.");
    public static readonly Error TemplateNotFound = Error.NotFound("notifications.templates.not_found", "The template was not found.");
    public static readonly Error DeliveryNotFound = Error.NotFound("notifications.deliveries.not_found", "The delivery was not found.");
}

// ---------------------------------------------------------------- in-app (any signed-in user)

public sealed record NotificationItem(
    Guid Id, string TemplateKey, string TitleAr, string TitleEn, string BodyAr, string BodyEn, string? Link, Guid? StudentId, DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt);

public sealed record MyNotifications(int UnreadCount, PageResponse<NotificationItem> Page);

public sealed record ListMyNotificationsQuery(bool UnreadOnly, int Page = 1, int PageSize = 20) : IQuery<MyNotifications>;

public sealed record MarkNotificationReadCommand(Guid Id) : ICommand;

public sealed record MarkAllNotificationsReadCommand : ICommand;

// ---------------------------------------------------------------- templates and deliveries (organization screens)

public sealed record TemplateItem(Guid Id, string Key, string Channel, string TitleAr, string TitleEn, string BodyAr, string BodyEn, bool IsActive, uint Version);

[BuildingBlocks.Scope.RequiresPermission(NotificationsPermissions.TemplatesManage)]
public sealed record ListTemplatesQuery : IQuery<IReadOnlyList<TemplateItem>>;

public sealed record TemplateInput(string TitleAr, string TitleEn, string BodyAr, string BodyEn, bool IsActive);

[BuildingBlocks.Scope.RequiresPermission(NotificationsPermissions.TemplatesManage)]
public sealed record UpdateTemplateCommand(Guid Id, TemplateInput Input, uint? ExpectedVersion) : ICommand<TemplateItem>;

/// <summary>A delivery with its destination masked.</summary>
public sealed record DeliveryItem(
    Guid Id, Guid NotificationId, Guid UserId, string TemplateKey, string Channel, string? Destination, string Status, int Attempts, string? LastError,
    DateTimeOffset CreatedAt, DateTimeOffset? SentAt);

[BuildingBlocks.Scope.RequiresPermission(NotificationsPermissions.DeliveriesView)]
public sealed record ListDeliveriesQuery(string? Status, string? Channel, int Page = 1, int PageSize = 50) : IQuery<PageResponse<DeliveryItem>>;

[BuildingBlocks.Scope.RequiresPermission(NotificationsPermissions.DeliveriesView)]
public sealed record RetryDeliveryCommand(Guid Id) : ICommand<DeliveryItem>;
