using BuildingBlocks.Events;
using Notifications.Contracts;
using Students.Contracts;
using Students.Contracts.Enrolments;
using Students.Contracts.Families;
using Students.Contracts.Scores;
using K = Notifications.Contracts.NotificationTemplateKeys;

namespace Notifications.Application.Features;

/// <summary>Tells the child's guardians with access about every action (F3, G1): in-app always, plus the primary
/// channel. The message names the part of the file that changed, never the values.</summary>
internal sealed class StudentMessages(IStudentDirectory students, INotificationSender sender)
{
    public async Task SendAsync(Guid studentId, string templateKey, CancellationToken ct, IReadOnlyCollection<Guid>? to = null,
        Action<Dictionary<string, string>>? more = null)
    {
        if ((await students.GetAsync([studentId], ct)).SingleOrDefault() is not { } student)
        {
            return;
        }

        IReadOnlyList<Guid> guardians = await students.GetGuardianUsersAsync(studentId, ct);
        IReadOnlyCollection<Guid> users = to is null ? guardians : [.. to.Intersect(guardians)];
        Dictionary<string, string> data = new()
        {
            ["studentAr"] = student.FullNameAr,
            ["studentEn"] = student.FullNameEn ?? student.FullNameAr,
            ["number"] = student.StudentNumber,
        };
        more?.Invoke(data);
        await sender.SendAsync(users, templateKey, data, studentId, $"/my-children/{studentId}", asGuardians: true, ct: ct);
    }

    public async Task SendEnrolmentAsync(Guid studentId, Guid enrolmentId, string templateKey, CancellationToken ct)
    {
        EnrolmentSummary? e = await students.GetEnrolmentAsync(enrolmentId, ct);
        await SendAsync(studentId, templateKey, ct, more: data =>
        {
            data["gradeAr"] = e?.GradeNameAr ?? string.Empty;
            data["gradeEn"] = e?.GradeNameEn ?? e?.GradeNameAr ?? string.Empty;
            data["groupAr"] = e?.GroupNameAr ?? string.Empty;
            data["groupEn"] = e?.GroupNameEn ?? e?.GroupNameAr ?? string.Empty;
            data["branchAr"] = e?.BranchNameAr ?? string.Empty;
            data["branchEn"] = e?.BranchNameEn ?? e?.BranchNameAr ?? string.Empty;
        });
    }
}

internal sealed class ParentLinkedNotification(StudentMessages messages) : IIntegrationEventHandler<ParentLinked>
{
    public Task HandleAsync(ParentLinked e, CancellationToken ct) =>
        e.HasAccess ? messages.SendAsync(e.StudentId, K.ParentLinked, ct, to: [e.UserId]) : Task.CompletedTask;
}

internal sealed class StudentRegisteredNotification(StudentMessages messages) : IIntegrationEventHandler<StudentRegistered>
{
    public Task HandleAsync(StudentRegistered e, CancellationToken ct) => messages.SendAsync(e.StudentId, K.StudentRegistered, ct);
}

internal sealed class StudentEnrolledNotification(StudentMessages messages) : IIntegrationEventHandler<StudentEnrolled>
{
    public Task HandleAsync(StudentEnrolled e, CancellationToken ct) => messages.SendEnrolmentAsync(e.StudentId, e.EnrolmentId, K.StudentEnrolled, ct);
}

internal sealed class StudentMovedNotification(StudentMessages messages) : IIntegrationEventHandler<StudentMoved>
{
    public Task HandleAsync(StudentMoved e, CancellationToken ct) => messages.SendEnrolmentAsync(e.StudentId, e.EnrolmentId, K.StudentMoved, ct);
}

internal sealed class StudentWithdrawnNotification(StudentMessages messages) : IIntegrationEventHandler<StudentWithdrawn>
{
    public Task HandleAsync(StudentWithdrawn e, CancellationToken ct) => messages.SendAsync(e.StudentId, K.StudentWithdrawn, ct);
}

internal sealed class StudentFileChangedNotification(StudentMessages messages) : IIntegrationEventHandler<StudentFileChanged>
{
    private static readonly Dictionary<string, (string Ar, string En)> Parts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["personal"] = ("البيانات الشخصية", "personal details"),
        [StudentFileChanged.Status] = ("حالة الطالب", "status"),
        ["photo"] = ("الصورة", "photo"),
        ["family"] = ("بيانات الأسرة", "family details"),
        ["guardians"] = ("أولياء الأمور", "guardians"),
        ["previous-schools"] = ("المدارس السابقة", "previous schools"),
        ["siblings"] = ("الإخوة", "brothers and sisters"),
    };

    public Task HandleAsync(StudentFileChanged e, CancellationToken ct) =>
        messages.SendAsync(e.StudentId, K.StudentFileChanged, ct, more: data =>
        {
            (string ar, string en) = Parts.GetValueOrDefault(e.What, (e.What, e.What));
            data["whatAr"] = ar;
            data["whatEn"] = en;
        });
}

internal sealed class StudentIdChangedNotification(StudentMessages messages) : IIntegrationEventHandler<StudentIdChanged>
{
    public Task HandleAsync(StudentIdChanged e, CancellationToken ct) => messages.SendAsync(e.StudentId, K.StudentIdChanged, ct);
}

internal sealed class TermResultPublishedNotification(StudentMessages messages) : IIntegrationEventHandler<TermResultPublished>
{
    public Task HandleAsync(TermResultPublished e, CancellationToken ct) => messages.SendAsync(e.StudentId, K.TermResultPublished, ct);
}

internal sealed class YearResultPublishedNotification(StudentMessages messages) : IIntegrationEventHandler<YearResultPublished>
{
    public Task HandleAsync(YearResultPublished e, CancellationToken ct) => messages.SendAsync(e.StudentId, K.YearResultPublished, ct);
}

/// <summary>The welcome to a new parent on the primary channel (F3, review fix): the set-password link itself
/// goes by email from Identity; this message tells the parent how to sign in with the phone.</summary>
internal sealed class ParentInvitedNotification(Identity.Contracts.Parents.IParentAccounts accounts, INotificationSender sender)
    : IIntegrationEventHandler<Identity.Contracts.Parents.ParentInvited>
{
    public async Task HandleAsync(Identity.Contracts.Parents.ParentInvited e, CancellationToken ct)
    {
        if ((await accounts.GetManyAsync([e.UserId], ct)).SingleOrDefault() is not { } parent)
        {
            return;
        }

        // No phone or email in the text: the console log of SMS masks only the destination.
        await sender.SendAsync([parent.Id], K.ParentInvited, new Dictionary<string, string>(), null, "/my-children", asGuardians: true, ct: ct);
    }
}
