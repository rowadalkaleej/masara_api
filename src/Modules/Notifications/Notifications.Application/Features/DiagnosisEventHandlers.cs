using BuildingBlocks.Events;
using Diagnosis.Contracts;
using Identity.Contracts.Users;
using Notifications.Contracts;
using Students.Contracts;
using K = Notifications.Contracts.NotificationTemplateKeys;

namespace Notifications.Application.Features;

/// <summary>Messages about the Diagnosis module. The text names the student and what happened, never the report, the
/// reason or anything from a diagnosis; the reader opens the link for that.</summary>
internal sealed class DiagnosisMessages(IStudentDirectory students, IUserDirectory users, INotificationSender sender)
{
    /// <summary>To the Supervisors of the student's branch, without the one who acted.</summary>
    public async Task ToSupervisorsAsync(Guid studentId, string templateKey, string link, CancellationToken ct, Guid? actedBy = null)
    {
        if (await StudentAsync(studentId, ct) is { } student)
        {
            IReadOnlyCollection<Guid> supervisors = await users.GetSupervisorsOfBranchAsync(student.BranchId, ct);
            await SendAsync([.. supervisors.Where(id => id != actedBy)], student, templateKey, link, ct);
        }
    }

    public async Task ToUserAsync(Guid userId, Guid studentId, string templateKey, string link, CancellationToken ct)
    {
        if (await StudentAsync(studentId, ct) is { } student)
        {
            await SendAsync([userId], student, templateKey, link, ct);
        }
    }

    public async Task ToGuardiansAsync(Guid studentId, string templateKey, CancellationToken ct)
    {
        if (await StudentAsync(studentId, ct) is { } student)
        {
            await SendAsync(await students.GetGuardianUsersAsync(studentId, ct), student, templateKey, $"/my-children/{studentId}", ct);
        }
    }

    /// <summary>To one guardian, while the student is still among their children.</summary>
    public async Task ToGuardianAsync(Guid userId, Guid studentId, string templateKey, CancellationToken ct)
    {
        if ((await students.GetGuardiansSeeingAsync(studentId, ct)).Contains(userId))
        {
            await ToUserAsync(userId, studentId, templateKey, $"/my-children/{studentId}", ct);
        }
    }

    private async Task<StudentSummary?> StudentAsync(Guid id, CancellationToken ct) => (await students.GetAsync([id], ct)).SingleOrDefault();

    private Task SendAsync(IReadOnlyCollection<Guid> to, StudentSummary student, string templateKey, string link, CancellationToken ct) =>
        sender.SendAsync(to, templateKey, new Dictionary<string, string>
        {
            ["studentAr"] = student.FullNameAr,
            ["studentEn"] = student.FullNameEn ?? student.FullNameAr,
            ["number"] = student.StudentNumber,
        }, student.Id, link, ct);
}

internal sealed class ReferralSubmittedNotification(DiagnosisMessages messages) : IIntegrationEventHandler<ReferralSubmitted>
{
    public Task HandleAsync(ReferralSubmitted e, CancellationToken ct) =>
        messages.ToSupervisorsAsync(e.StudentId, K.ReferralSubmitted, $"/diagnosis/referrals/{e.ReferralId}", ct);
}

internal sealed class ReferralAcceptedNotification(DiagnosisMessages messages) : IIntegrationEventHandler<ReferralAccepted>
{
    public Task HandleAsync(ReferralAccepted e, CancellationToken ct) =>
        messages.ToUserAsync(e.SentBy, e.StudentId, K.ReferralAccepted, $"/diagnosis/referrals/{e.ReferralId}", ct);
}

internal sealed class ReferralDeclinedNotification(DiagnosisMessages messages) : IIntegrationEventHandler<ReferralDeclined>
{
    public Task HandleAsync(ReferralDeclined e, CancellationToken ct) =>
        messages.ToUserAsync(e.SentBy, e.StudentId, K.ReferralDeclined, $"/diagnosis/referrals/{e.ReferralId}", ct);
}

internal sealed class ReportExpectedNotification(DiagnosisMessages messages) : IIntegrationEventHandler<ReportExpectedDateReached>
{
    public Task HandleAsync(ReportExpectedDateReached e, CancellationToken ct) =>
        messages.ToSupervisorsAsync(e.StudentId, K.ReportExpected, $"/diagnosis/students/{e.StudentId}", ct);
}

internal sealed class ReportUploadedNotification(DiagnosisMessages messages) : IIntegrationEventHandler<GuardianReportUploaded>
{
    public Task HandleAsync(GuardianReportUploaded e, CancellationToken ct) =>
        messages.ToSupervisorsAsync(e.StudentId, K.ReportUploaded, $"/diagnosis/students/{e.StudentId}", ct, actedBy: e.UploadedBy);
}

internal sealed class ReportUploadAcceptedNotification(DiagnosisMessages messages) : IIntegrationEventHandler<GuardianReportAccepted>
{
    public Task HandleAsync(GuardianReportAccepted e, CancellationToken ct) =>
        messages.ToGuardianAsync(e.UploadedBy, e.StudentId, K.ReportUploadAccepted, ct);
}

internal sealed class EducationalDiagnosisStartedNotification(DiagnosisMessages messages) : IIntegrationEventHandler<GuardianToldOfEducationalDiagnosis>
{
    public Task HandleAsync(GuardianToldOfEducationalDiagnosis e, CancellationToken ct) =>
        messages.ToGuardiansAsync(e.StudentId, K.EducationalDiagnosisStarted, ct);
}
