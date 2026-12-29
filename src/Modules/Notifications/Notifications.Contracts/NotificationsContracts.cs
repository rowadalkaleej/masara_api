using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Configuration.Contracts.Settings;
using Identity.Contracts.Access;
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

/// <summary>Template keys, one per event that tells a parent (F3, G1) or a staff member something.</summary>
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

    // To the person who asked for an erasure, who may have no account: by SMS or e-mail to the contact on the request, in both languages. Never in the app.
    public const string ErasureExtended = "students.erasure_extended";
    public const string ErasureRefused = "students.erasure_refused";
    public const string ErasureApproved = "students.erasure_approved";

    /// <summary>As <see cref="ErasureApproved"/>, when the medical records stay.</summary>
    public const string ErasureApprovedMedicalKept = "students.erasure_approved_medical_kept";

    /// <summary>To the Organization Administrators, in the app only, once a year: the data of some students was kept long enough.</summary>
    public const string ErasurePeriodsEnded = "students.erasure_periods_ended";

    /// <summary>The welcome to a new parent (F3): how to sign in with the phone.</summary>
    public const string ParentInvited = "parents.invited";

    /// <summary>A message in a conversation, for the people in it other than its author.</summary>
    public const string ConversationMessagePosted = "conversations.message_posted";

    /// <summary>A progress report answers a report request: for whoever is told of a message of a Supervisor in it. Outside the app it carries the link only.</summary>
    public const string ConversationRequestedReportReady = "conversations.requested_report_ready";

    /// <summary>To a care team member, in the app only: a Supervisor added them to a conversation.</summary>
    public const string ConversationMemberAdded = "conversations.member_added";

    /// <summary>To the guardians: a Supervisor asks them to do activities at home. They are told once and never reminded.</summary>
    public const string ConversationActivityRequest = "conversations.activity_request";

    /// <summary>To the Supervisors of a branch, also on the main channel: a conversation waits for them too long.</summary>
    public const string ConversationOverdue = "conversations.overdue";

    // To staff, in the app only.
    public const string ReferralSubmitted = "diagnosis.referral_submitted";
    public const string ReferralAccepted = "diagnosis.referral_accepted";
    public const string ReferralDeclined = "diagnosis.referral_declined";

    /// <summary>To the Supervisors of the student's branch, in the app only: the report of a medical diagnosis is due.</summary>
    public const string ReportExpected = "diagnosis.report_expected";

    /// <summary>To the Supervisors of the student's branch, in the app only: a guardian's report waits for them.</summary>
    public const string ReportUploaded = "diagnosis.report_uploaded";

    /// <summary>To the guardian who uploaded the report; outside the app it carries the link only.</summary>
    public const string ReportUploadAccepted = "diagnosis.report_upload_accepted";

    // The diagnosis sections, to staff, in the app only. To the one who gets a section, and to the one who signed it when it
    // is returned; to the one who returned it when it is signed again; the other two to the Supervisors of the student's branch.
    public const string SectionAssigned = "diagnosis.section_to_fill";
    public const string SectionReturned = "diagnosis.section_sent_back";
    public const string SectionSignedAgain = "diagnosis.section_signed_again";
    public const string EducationalDiagnosisSubmitted = "diagnosis.educational_diagnosis_submitted";
    public const string SectionsToReassign = "diagnosis.sections_to_reassign";

    /// <summary>To the care team, in the app only.</summary>
    public const string EducationalDiagnosisApproved = "diagnosis.educational_diagnosis_approved";

    /// <summary>To the Supervisors of the student's branch, in the app only: an Under observation outcome is to be decided.</summary>
    public const string ReviewDateReached = "diagnosis.review_date_reached";

    /// <summary>To the Supervisors of the student's branch, in the app only: the due date of a re-diagnosis has come.</summary>
    public const string ReDiagnosisDue = "diagnosis.re_diagnosis_due";

    /// <summary>To the Supervisors of the student's branch, in the app only: a medical diagnosis came after the approval.</summary>
    public const string MedicalDiagnosisAdded = "diagnosis.medical_diagnosis_added";

    /// <summary>To the Supervisors of the student's branch, in the app only: the student has a new Draft IEP, from an approved diagnosis or prepared
    /// from the Active one.</summary>
    public const string IepDraftCreated = "iep.draft_created";

    /// <summary>To the care team, in the app only: a Supervisor changed something on the IEP.</summary>
    public const string IepEdited = "iep.edited";

    /// <summary>To the Supervisors of the student's branch, in the app only: a Draft IEP should be active in a few days.</summary>
    public const string IepActivationNear = "iep.activation_near";

    /// <summary>To the Supervisors of the student's branch, in the app only: someone who is responsible for objectives of the IEP left
    /// the care team.</summary>
    public const string IepObjectivesToReassign = "iep.objectives_to_reassign";

    /// <summary>To the Supervisors of the student's branch, in the app only: an objective in own words waits for their decision.</summary>
    public const string IepPendingObjectiveSent = "iep.pending_objective_sent";

    /// <summary>To who wrote it, in the app only: a Supervisor rejected the objective. With the reason.</summary>
    public const string IepPendingObjectiveRejected = "iep.pending_objective_rejected";

    /// <summary>To the Supervisors of the student's branch, in the app only: something was suggested for the IEP and waits for a
    /// decision.</summary>
    public const string IepSuggestionWaiting = "iep.suggestion_waiting";

    /// <summary>To the Supervisors of the student's branch, in the app only: somebody proposed a change of a Complete session, which waits for a
    /// decision.</summary>
    public const string IepSessionChangeProposed = "iep.session_change_proposed";

    /// <summary>To who proposed it, in the app only: a Supervisor accepted the change.</summary>
    public const string IepSessionChangeAccepted = "iep.session_change_accepted";

    /// <summary>To who proposed it, in the app only: the change was rejected. With the reason.</summary>
    public const string IepSessionChangeRejected = "iep.session_change_rejected";

    /// <summary>To the Supervisors of the student's branch, in the app only: somebody proposed to remove a file of a signed session, which waits for a
    /// decision.</summary>
    public const string IepFileRemovalProposed = "iep.file_removal_proposed";

    /// <summary>To who proposed it, in the app only: a Supervisor accepted it, and the file is hidden from the session.</summary>
    public const string IepFileRemovalAccepted = "iep.file_removal_accepted";

    /// <summary>To who proposed it, in the app only: it was rejected, and the file stays. With the reason.</summary>
    public const string IepFileRemovalRejected = "iep.file_removal_rejected";

    /// <summary>To the guardians: a Supervisor shows them a file of a session. One a day while it is unread; outside the app it carries the link only.</summary>
    public const string IepSessionFileToSee = "iep.session_file_to_see";

    /// <summary>To the Supervisors of the student's branch and who is responsible for the objective, in the app only: its mastery rule is met, and it waits for
    /// a Supervisor to confirm it.</summary>
    public const string IepRuleMet = "iep.rule_met";

    /// <summary>To who holds the session and the Supervisors of the student's branch, in the app only: it was started, and nobody saved it for twice its planned
    /// length.</summary>
    public const string IepSessionLeftOpen = "iep.session_left_open";

    /// <summary>To the Supervisors of the student's branch, in the app only: the mastery rule of a Mastered objective is no longer met. They decide whether to
    /// reopen it.</summary>
    public const string IepRuleNoLongerMet = "iep.rule_no_longer_met";

    /// <summary>To the Supervisors of the student's branch, in the app only: the follow-up check of a Mastered objective did not reach the target. They decide
    /// whether to reopen it.</summary>
    public const string IepCheckNotReached = "iep.check_not_reached";

    /// <summary>To the Supervisors of the student's branch and who is responsible for the objective, in the app only: it needs review, because none of its last
    /// results is better than the best one before them.</summary>
    public const string IepNoImprovement = "iep.no_improvement";

    /// <summary>The same because it had no session for some time.</summary>
    public const string IepNoSession = "iep.no_session";

    /// <summary>To the guardians when the IEP of their child became visible to them; outside the app it carries the link only.</summary>
    public const string IepToRead = "iep.to_read";

    /// <summary>To the guardians when something changed in what they see of the IEP, or they are shown more of it; outside the app it carries the
    /// link only.</summary>
    public const string IepNewsToRead = "iep.news_to_read";

    /// <summary>To the guardians each time a progress report of their child is published; outside the app it carries the link only.</summary>
    public const string IepReportPublished = "iep.report_published";

    /// <summary>To the same people when a newer version of a report takes the place of the one they read; outside the app it carries the link only.</summary>
    public const string IepReportUpdated = "iep.report_updated";

    /// <summary>To the same people, in the app only: a report was withdrawn. It leads to the reports that are there.</summary>
    public const string IepReportWithdrawn = "iep.report_withdrawn";

    /// <summary>To the Supervisors of the student's branch and the care team, in the app only: an Active IEP is near its end date.</summary>
    public const string IepNoticeStarted = "iep.notice_started";

    /// <summary>To the Supervisors of the student's branch, in the app only: a term is near its end, and they can review the Active IEP.</summary>
    public const string IepReviewReminder = "iep.review_reminder";

    /// <summary>To the Supervisors of the branch a student moved to, in the app only: the Active IEP needs new providers.</summary>
    public const string IepProvidersToSet = "iep.providers_to_set";

    /// <summary>To the Supervisors of the student's branch, in the app only: the student left the school and the IEP is still open.</summary>
    public const string IepStudentLeft = "iep.student_left";

    /// <summary>To the Supervisors of the student's branch, in the app only: a re-diagnosis did not end as Eligible while an IEP is
    /// Active.</summary>
    public const string IepEligibilityChanged = "iep.eligibility_changed";

    /// <summary>To the teachers of the student's group who are not on the care team, in the app only: there are new or changed
    /// accommodations. It leads to a view of these alone.</summary>
    public const string IepClassAccommodations = "iep.class_accommodations";

    /// <summary>To each teacher with a session in the week when a Supervisor approves its Class Schedule; outside the app it carries the link only.</summary>
    public const string ClassScheduleApproved = "iep.class_schedule_approved";

    /// <summary>To the teacher concerned, in the app only: a Supervisor changed an approved week. One for each week until it is read.</summary>
    public const string ClassScheduleChanged = "iep.class_schedule_changed";

    /// <summary>To the Supervisors of a branch, in the app only: a new Day off is on the day of sessions, which need rescheduling.</summary>
    public const string IepDayOffSessions = "iep.day_off_sessions";

    /// <summary>The same when a teacher or a specialist was marked absent.</summary>
    public const string IepAbsenceSessions = "iep.absence_sessions";

    /// <summary>To the Supervisors of the student's branch, in the app only: the provider of a session service left the care team.</summary>
    public const string IepSessionsToReassign = "iep.sessions_to_reassign";

    /// <summary>To the guardians, in the app only: a session of their child in the coming days changed.</summary>
    public const string IepWeekChanged = "iep.week_changed";

    /// <summary>To the guardians, in the app only: a session of their child in the coming days is no longer on its day, and the new day is not known to them.</summary>
    public const string IepSessionOffDay = "iep.session_off_day";

    /// <summary>To the guardians when a diagnosis is approved; outside the app it carries the link only.</summary>
    public const string EducationalDiagnosisToRead = "diagnosis.educational_diagnosis_to_read";

    /// <summary>To the guardians when a part of the diagnosis that was hidden is shown; outside the app it carries the link
    /// only.</summary>
    public const string DiagnosisPartShown = "diagnosis.part_shown";

    /// <summary>To the guardians when a Supervisor asks them about their child; outside the app it carries the link only.</summary>
    public const string QuestionsFromSchool = "diagnosis.questions_from_school";

    /// <summary>To the Head Supervisors, in the app only: an own text waits to join the catalog.</summary>
    public const string OwnTextWaiting = "catalog.own_text_waiting";

    /// <summary>To the Branch Managers of a branch, in the app only: the appointment of a Supervisor waits for their approval.</summary>
    public const string SupervisorAppointmentAsked = "identity.supervisor_appointment_asked";

    /// <summary>To whoever made the appointment, in the app only: a Branch Manager approved it.</summary>
    public const string SupervisorAppointmentApproved = "identity.supervisor_appointment_approved";

    /// <summary>The same when it was declined. With the reason.</summary>
    public const string SupervisorAppointmentDeclined = "identity.supervisor_appointment_declined";

    /// <summary>To the guardians when the Supervisor chose so; outside the app it carries the link only.</summary>
    public const string EducationalDiagnosisStarted = "diagnosis.educational_diagnosis_started";

    public static IReadOnlyList<string> All { get; } =
    [
        ParentLinked, StudentRegistered, StudentEnrolled, StudentMoved, StudentWithdrawn, StudentFileChanged, StudentIdChanged,
        TermResultPublished, YearResultPublished, OneTimeCode, ParentInvited, ConversationMessagePosted, ConversationOverdue, ConversationMemberAdded,
        ConversationActivityRequest, ConversationRequestedReportReady, ReferralSubmitted, ReferralAccepted, ReferralDeclined,
        ReportExpected, EducationalDiagnosisStarted, OwnTextWaiting,
        SectionAssigned, SectionReturned, SectionSignedAgain, EducationalDiagnosisSubmitted, SectionsToReassign,
        ReportUploaded, ReportUploadAccepted, EducationalDiagnosisApproved, ReviewDateReached, EducationalDiagnosisToRead,
        ReDiagnosisDue, MedicalDiagnosisAdded, DiagnosisPartShown, QuestionsFromSchool, IepDraftCreated,
        IepEdited, IepActivationNear, IepObjectivesToReassign, IepPendingObjectiveSent, IepPendingObjectiveRejected, IepSuggestionWaiting,
        IepToRead, IepNewsToRead, IepNoticeStarted, IepProvidersToSet, IepStudentLeft, IepEligibilityChanged, IepClassAccommodations,
        IepReviewReminder, IepSessionChangeProposed, IepSessionChangeAccepted, IepSessionChangeRejected, ClassScheduleApproved, ClassScheduleChanged,
        IepRuleMet, IepSessionLeftOpen, IepRuleNoLongerMet, IepCheckNotReached, IepNoImprovement, IepNoSession, IepReportPublished,
        IepReportUpdated, IepReportWithdrawn, IepFileRemovalProposed, IepFileRemovalAccepted, IepFileRemovalRejected, IepSessionFileToSee,
        IepDayOffSessions, IepAbsenceSessions, IepSessionsToReassign, IepWeekChanged, IepSessionOffDay,
        ErasureExtended, ErasureRefused, ErasureApproved, ErasureApprovedMedicalKept, ErasurePeriodsEnded,
        SupervisorAppointmentAsked, SupervisorAppointmentApproved, SupervisorAppointmentDeclined,
    ];

    /// <summary>Those with no template outside the app, so nothing is sent there. The others have one on every channel.</summary>
    public static IReadOnlyList<string> InAppOnly { get; } =
    [
        ConversationMemberAdded, ReferralSubmitted, ReferralAccepted, ReferralDeclined, ReportExpected, ReportUploaded,
        SectionAssigned, SectionReturned, SectionSignedAgain, EducationalDiagnosisSubmitted, SectionsToReassign,
        EducationalDiagnosisApproved, ReviewDateReached, ReDiagnosisDue, MedicalDiagnosisAdded, OwnTextWaiting, IepDraftCreated,
        IepEdited, IepActivationNear, IepObjectivesToReassign, IepPendingObjectiveSent, IepPendingObjectiveRejected, IepSuggestionWaiting,
        IepNoticeStarted, IepProvidersToSet, IepStudentLeft, IepEligibilityChanged, IepClassAccommodations, IepReviewReminder,
        IepSessionChangeProposed, IepSessionChangeAccepted, IepSessionChangeRejected, ClassScheduleChanged, IepRuleMet, IepSessionLeftOpen,
        IepRuleNoLongerMet, IepCheckNotReached, IepNoImprovement, IepNoSession, IepReportWithdrawn, IepFileRemovalProposed,
        IepFileRemovalAccepted, IepFileRemovalRejected, ErasurePeriodsEnded, IepDayOffSessions,
        IepAbsenceSessions, IepSessionsToReassign, IepWeekChanged, IepSessionOffDay,
        SupervisorAppointmentAsked, SupervisorAppointmentApproved, SupervisorAppointmentDeclined,
    ];

    /// <summary>Those that tell the guardians of something new in the diagnosis or the IEP of their child: to see, to answer, or only that it
    /// happened. Together they come with at most one link for each student and day on the main channel.</summary>
    public static IReadOnlyList<string> NewlyShown { get; } =
    [
        EducationalDiagnosisStarted, ReportUploadAccepted, EducationalDiagnosisToRead, DiagnosisPartShown, QuestionsFromSchool, IepToRead, IepNewsToRead,
        IepSessionFileToSee,
    ];

    /// <summary>Those that link to a conversation.</summary>
    public static IReadOnlyList<string> OfConversations { get; } =
        [ConversationMessagePosted, ConversationOverdue, ConversationMemberAdded, ConversationActivityRequest, ConversationRequestedReportReady];
}

/// <summary>Sends a notification to users: always in-app, plus the organization's primary channel (H3) unless the
/// caller asks for in-app only or the event has no template outside the app. Values
/// in <paramref name="data"/> fill the template's <c>{placeholders}</c>; a value with an <c>Ar</c>/<c>En</c> pair
/// (<c>studentAr</c>, <c>studentEn</c>) is chosen by the recipient's language, and <c>{link}</c> is <paramref name="link"/>
/// as a full web address. <c>subjectId</c> is the id, in the module that sends it, of the one thing it is about, for
/// <see cref="INotificationMarks"/>. <c>asGuardians</c> says that they are told as guardians of the student, and not as staff, who can be the same people:
/// that is hidden while the student is suspended or the Guardian portal is closed, and nothing of it leaves on the primary channel then.</summary>
public interface INotificationSender
{
    Task SendAsync(IReadOnlyCollection<Guid> userIds, string templateKey, IReadOnlyDictionary<string, string> data, Guid? studentId, string? link,
        Guid? subjectId = null, bool asGuardians = false, CancellationToken ct = default);

    /// <summary>As <see cref="SendAsync"/>, for a key of <see cref="NotificationTemplateKeys.NewlyShown"/>: on the primary channel a
    /// guardian gets one link a day for each student, by the clock of the branch. What comes later that day is in the app
    /// only.</summary>
    /// <param name="unlessUnread">Passes over who has an unread notification of the same day with the same link. For news that can come many
    /// times in a row, and that the reader finds all together where the link leads.</param>
    Task SendNewlyShownAsync(IReadOnlyCollection<Guid> userIds, string templateKey, IReadOnlyDictionary<string, string> data, Guid studentId, Guid branchId,
        string link, bool unlessUnread = false, CancellationToken ct = default);

    /// <summary>As <see cref="SendAsync"/>, with nothing sent on the primary channel.</summary>
    Task SendInAppAsync(IReadOnlyCollection<Guid> userIds, string templateKey, IReadOnlyDictionary<string, string> data, Guid? studentId, string? link,
        Guid? subjectId = null, bool asGuardians = false, CancellationToken ct = default);

    /// <summary>As <see cref="SendInAppAsync"/>, but not to who has an unread notification with the same key and link, whatever its day. Of two at the same
    /// moment only one is kept. For news that can come many times in a row, and that the reader finds all together where the link leads.</summary>
    /// <param name="studentId">Whom it is about, so that it goes when the student is erased; null when it is about none.</param>
    Task SendInAppUnlessUnreadAsync(IReadOnlyCollection<Guid> userIds, string templateKey, IReadOnlyDictionary<string, string> data, string link,
        Guid? studentId = null, bool asGuardians = false, CancellationToken ct = default);
}

/// <summary>Says of notifications that were sent before that nothing waits any more: their users do not have to open them. Which ones
/// is told by the keys and the link they were sent with, and by their subject: those about one of the <c>subjectIds</c>, and of those
/// sent without a subject the ones from before <c>othersBefore</c>. Marking twice changes nothing, and the first time is kept. Like
/// <see cref="INotificationSender"/>, for the handler of an integration event, or for a command that a periodic job runs.</summary>
public interface INotificationMarks
{
    /// <summary>Somebody dealt with what these users were told: it leaves their unread count and stays in their list as handled,
    /// also for who had read it.</summary>
    Task MarkHandledAsync(IReadOnlyCollection<Guid> userIds, IReadOnlyCollection<string> templateKeys, string link, IReadOnlyCollection<Guid> subjectIds,
        DateTimeOffset othersBefore, CancellationToken ct = default);

    /// <summary>The same for everyone who was told with this key and link, whoever they were: of all those about a subject, only the ones
    /// about one of <paramref name="stillWaiting"/> stay. One without a subject stays as it is.</summary>
    Task MarkHandledExceptAsync(string templateKey, string link, IReadOnlyCollection<Guid> stillWaiting, CancellationToken ct = default);

    /// <summary>What the link leads to was deleted: nothing about it waits for anybody any more, and these lead nowhere. They stay in the list with
    /// what they said.</summary>
    Task MarkGoneAsync(string link, CancellationToken ct = default);

    /// <summary>The user has seen these where the link leads.</summary>
    Task MarkReadAsync(Guid userId, IReadOnlyCollection<string> templateKeys, string link, IReadOnlyCollection<Guid> subjectIds,
        DateTimeOffset othersBefore, CancellationToken ct = default);

    /// <summary>The same for everyone who was told, also who does not see it at the moment: there is nothing more to open under it.</summary>
    Task MarkReadByAllAsync(IReadOnlyCollection<string> templateKeys, string link, IReadOnlyCollection<Guid> subjectIds, DateTimeOffset othersBefore,
        CancellationToken ct = default);
}

public static class NotificationsErrors
{
    public static readonly Error CodeRateLimited = Error.Conflict("notifications.codes.rate_limited", "Too many codes were sent to this phone. Try again later.");
    public static readonly Error PhoneInvalid = Error.BadRequest("notifications.codes.phone_invalid", "Enter a valid phone number.");
    public static readonly Error NotificationNotFound = Error.NotFound("notifications.not_found", "The notification was not found.");
    public static readonly Error TemplateNotFound = Error.NotFound("notifications.templates.not_found", "The template was not found.");
    public static readonly Error DeliveryNotFound = Error.NotFound("notifications.deliveries.not_found", "The delivery was not found.");
    public static readonly Error StudentSuspended =
        Error.Conflict("notifications.deliveries.student_suspended", "The student is suspended: nothing about them is sent to the guardians for now.");
}

// ---------------------------------------------------------------- in-app (any signed-in user)

/// <summary><see cref="Portal"/>: the portal of the reader the link belongs to, as things are now; null without a link.
/// It says where the link leads, whatever roles the reader holds. <see cref="HandledAt"/>: since when nothing waits for the reader,
/// because somebody dealt with it.</summary>
public sealed record NotificationItem(
    Guid Id, string TemplateKey, string TitleAr, string TitleEn, string BodyAr, string BodyEn, string? Link, Guid? StudentId, DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt, DateTimeOffset? HandledAt, Portal? Portal);

/// <summary>What is neither read nor handled is unread.</summary>
public sealed record MyNotifications(int UnreadCount, PageResponse<NotificationItem> Page);

public sealed record ListMyNotificationsQuery(bool UnreadOnly, int Page = 1, int PageSize = 20) : IQuery<MyNotifications>;

public sealed record MarkNotificationReadCommand(Guid Id) : ICommand;

public sealed record MarkAllNotificationsReadCommand : ICommand;

// ---------------------------------------------------------------- templates and deliveries (organization screens)

public sealed record TemplateItem(Guid Id, string Key, string Channel, string TitleAr, string TitleEn, string BodyAr, string BodyEn, uint Version);

[BuildingBlocks.Scope.RequiresPermission(NotificationsPermissions.TemplatesManage)]
public sealed record ListTemplatesQuery : IQuery<IReadOnlyList<TemplateItem>>;

public sealed record TemplateInput(string TitleAr, string TitleEn, string BodyAr, string BodyEn);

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
