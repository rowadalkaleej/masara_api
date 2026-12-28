using BuildingBlocks.Events;
using Diagnosis.Contracts;
using Diagnosis.Contracts.CareTeam;
using Diagnosis.Contracts.GuardianView;
using Diagnosis.Contracts.Sections;
using Diagnosis.Contracts.SupervisorWork;
using Identity.Contracts.Users;
using Notifications.Contracts;
using Students.Contracts;
using K = Notifications.Contracts.NotificationTemplateKeys;

namespace Notifications.Application.Features;

/// <summary>Messages about the Diagnosis module. The text names the student and what happened, never the report, the
/// reason or anything from a diagnosis; the reader opens the link for that. Only a returned section comes with its
/// reason.</summary>
internal sealed class DiagnosisMessages(IStudentDirectory students, IUserDirectory users, ICareTeamDirectory careTeams, INotificationSender sender)
{
    /// <summary>To the Supervisors of the student's branch, without <paramref name="actor"/>, who knows.</summary>
    public async Task ToSupervisorsAsync(Guid studentId, string templateKey, string link, Guid subjectId, CancellationToken ct, Guid? actor = null)
    {
        if (await StudentAsync(studentId, ct) is { } student)
        {
            await SendAsync(
                [.. (await users.GetSupervisorsOfBranchAsync(student.BranchId, ct)).Where(s => s != actor)], student, templateKey, link, ct, subjectId: subjectId);
        }
    }

    /// <summary>Whether they are among those <see cref="ToSupervisorsAsync"/> tells.</summary>
    public async Task<bool> IsSupervisorToTellAsync(Guid studentId, Guid userId, CancellationToken ct) =>
        await StudentAsync(studentId, ct) is { } student && (await users.GetSupervisorsOfBranchAsync(student.BranchId, ct)).Contains(userId);

    /// <summary>To the care team members who still work in the student's branch, without <paramref name="actor"/>, who
    /// knows.</summary>
    public async Task ToCareTeamAsync(Guid studentId, string templateKey, string link, Guid actor, CancellationToken ct)
    {
        Guid[] members = [.. (await careTeams.GetMembersAsync([studentId], ct)).Select(m => m.UserId).Where(m => m != actor)];
        if (members.Length > 0 && await StudentAsync(studentId, ct) is { } student)
        {
            await SendAsync(
                [.. (await users.GetTeachersAndSpecialistsAsync([student.BranchId], members, ct)).Select(w => w.UserId)], student, templateKey, link, ct);
        }
    }

    public async Task ToUserAsync(Guid userId, Guid studentId, string templateKey, string link, CancellationToken ct, string? reason = null)
    {
        if (await StudentAsync(studentId, ct) is { } student)
        {
            await SendAsync([userId], student, templateKey, link, ct, reason);
        }
    }

    public async Task ToGuardiansAsync(Guid studentId, string templateKey, CancellationToken ct)
    {
        if (await StudentAsync(studentId, ct) is { } student)
        {
            await SendNewlyShownAsync(await students.GetGuardianUsersAsync(studentId, ct), student, templateKey, $"/my-children/{studentId}", ct);
        }
    }

    /// <summary>To one guardian, while the student is still among their children.</summary>
    public async Task ToGuardianAsync(Guid userId, Guid studentId, string templateKey, CancellationToken ct)
    {
        if ((await students.GetGuardiansSeeingAsync(studentId, ct)).Contains(userId) && await StudentAsync(studentId, ct) is { } student)
        {
            await SendNewlyShownAsync([userId], student, templateKey, $"/my-children/{studentId}", ct);
        }
    }

    /// <summary>To the guardians who see the student among their children: there is something new for them to see. Without
    /// <paramref name="actor"/>, who may be one of them and knows.</summary>
    public async Task ToGuardiansNewlyShownAsync(Guid studentId, string templateKey, string link, Guid actor, CancellationToken ct)
    {
        if (await StudentAsync(studentId, ct) is { } student)
        {
            await SendNewlyShownAsync([.. (await students.GetGuardiansSeeingAsync(studentId, ct)).Where(g => g != actor)], student, templateKey, link, ct);
        }
    }

    private async Task<StudentSummary?> StudentAsync(Guid id, CancellationToken ct) => (await students.GetAsync([id], ct)).SingleOrDefault();

    private Task SendAsync(
        IReadOnlyCollection<Guid> to, StudentSummary student, string templateKey, string link, CancellationToken ct, string? reason = null,
        Guid? subjectId = null)
    {
        Dictionary<string, string> data = DataOf(student);
        if (reason is not null)
        {
            data["reason"] = reason;
        }

        return sender.SendAsync(to, templateKey, data, student.Id, link, subjectId, ct: ct);
    }

    /// <summary>For the guardians: at most one link a day outside the app.</summary>
    private Task SendNewlyShownAsync(IReadOnlyCollection<Guid> to, StudentSummary student, string templateKey, string link, CancellationToken ct) =>
        sender.SendNewlyShownAsync(to, templateKey, DataOf(student), student.Id, student.BranchId, link, ct: ct);

    private static Dictionary<string, string> DataOf(StudentSummary student) => new()
    {
        ["studentAr"] = student.FullNameAr,
        ["studentEn"] = student.FullNameEn ?? student.FullNameAr,
        ["number"] = student.StudentNumber,
    };
}

internal sealed class ReferralSubmittedNotification(SupervisorWorkMessages messages) : IIntegrationEventHandler<ReferralSubmitted>
{
    public Task HandleAsync(ReferralSubmitted e, CancellationToken ct) =>
        messages.TellAsync(e.StudentId, new WaitingWork(SupervisorWorkKind.Referral, e.ReferralId), $"/diagnosis/referrals/{e.ReferralId}", ct, e.SentBy);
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

internal sealed class ReportExpectedNotification(SupervisorWorkMessages messages) : IIntegrationEventHandler<ReportExpectedDateReached>
{
    public Task HandleAsync(ReportExpectedDateReached e, CancellationToken ct) =>
        messages.TellAsync(e.StudentId, new WaitingWork(SupervisorWorkKind.ExpectedReport, e.MedicalDiagnosisId), $"/diagnosis/students/{e.StudentId}", ct);
}

internal sealed class ReportUploadedNotification(SupervisorWorkMessages messages) : IIntegrationEventHandler<GuardianReportUploaded>
{
    public Task HandleAsync(GuardianReportUploaded e, CancellationToken ct) =>
        messages.TellAsync(
            e.StudentId, new WaitingWork(SupervisorWorkKind.GuardianUpload, e.UploadId), $"/diagnosis/students/{e.StudentId}", ct, e.UploadedBy);
}

internal sealed class ReportUploadAcceptedNotification(DiagnosisMessages messages) : IIntegrationEventHandler<GuardianReportAccepted>
{
    public Task HandleAsync(GuardianReportAccepted e, CancellationToken ct) =>
        messages.ToGuardianAsync(e.UploadedBy, e.StudentId, K.ReportUploadAccepted, ct);
}

/// <summary>Not while the diagnosis is hidden from the guardians, and not later either.</summary>
internal sealed class EducationalDiagnosisStartedNotification(DiagnosisMessages messages, IGuardianVisibility visibility)
    : IIntegrationEventHandler<GuardianToldOfEducationalDiagnosis>
{
    public async Task HandleAsync(GuardianToldOfEducationalDiagnosis e, CancellationToken ct)
    {
        if (!await visibility.IsHiddenAsync(e.EducationalDiagnosisId, ct))
        {
            await messages.ToGuardiansAsync(e.StudentId, K.EducationalDiagnosisStarted, ct);
        }
    }
}

internal sealed class SectionAssignedNotification(DiagnosisMessages messages) : IIntegrationEventHandler<SectionAssigned>
{
    public Task HandleAsync(SectionAssigned e, CancellationToken ct) =>
        messages.ToUserAsync(e.AssigneeId, e.StudentId, K.SectionAssigned, $"/diagnosis/sections/{e.SectionId}", ct);
}

internal sealed class SectionReturnedNotification(DiagnosisMessages messages, ISectionReturnReasons reasons) : IIntegrationEventHandler<SectionReturned>
{
    public async Task HandleAsync(SectionReturned e, CancellationToken ct) =>
        await messages.ToUserAsync(
            e.ToldTo, e.StudentId, K.SectionReturned, $"/diagnosis/sections/{e.SectionId}", ct,
            (await reasons.GetManyAsync([e.SectionId], ct)).GetValueOrDefault(e.SectionId, string.Empty));
}

/// <summary>Not to a Supervisor who is told that the same signature submitted the diagnosis.</summary>
internal sealed class SectionSignedAgainNotification(DiagnosisMessages messages) : IIntegrationEventHandler<SectionSignedAgain>
{
    public async Task HandleAsync(SectionSignedAgain e, CancellationToken ct)
    {
        if (e.SubmittedDiagnosisId is null || !await messages.IsSupervisorToTellAsync(e.StudentId, e.ToldTo, ct))
        {
            await messages.ToUserAsync(e.ToldTo, e.StudentId, K.SectionSignedAgain, $"/diagnosis/sections/{e.SectionId}", ct);
        }
    }
}

internal sealed class EducationalDiagnosisSubmittedNotification(SupervisorWorkMessages messages) : IIntegrationEventHandler<EducationalDiagnosisSubmitted>
{
    public Task HandleAsync(EducationalDiagnosisSubmitted e, CancellationToken ct) =>
        messages.TellAsync(
            e.StudentId, new WaitingWork(SupervisorWorkKind.SubmittedDiagnosis, e.EducationalDiagnosisId),
            $"/diagnosis/educational-diagnoses/{e.EducationalDiagnosisId}", ct, e.By);
}

/// <summary>The one place that says who is told of an approval. The guardians come last: a message that went out on the main
/// channel is not taken back when something after it fails.</summary>
internal sealed class EducationalDiagnosisApprovedNotification(DiagnosisMessages messages, IGuardianVisibility visibility)
    : IIntegrationEventHandler<EducationalDiagnosisApproved>
{
    public async Task HandleAsync(EducationalDiagnosisApproved e, CancellationToken ct)
    {
        await messages.ToCareTeamAsync(
            e.StudentId, K.EducationalDiagnosisApproved, $"/diagnosis/educational-diagnoses/{e.EducationalDiagnosisId}", e.ApprovedBy, ct);
        if ((await visibility.GetShownAsync([e.EducationalDiagnosisId], ct)).Count > 0)
        {
            await messages.ToGuardiansNewlyShownAsync(
                e.StudentId, K.EducationalDiagnosisToRead, $"/my-children/{e.StudentId}/diagnosis/{e.EducationalDiagnosisId}", e.ApprovedBy, ct);
        }
    }
}

/// <summary>Not when it was hidden again meanwhile.</summary>
internal sealed class HiddenPartShownNotification(DiagnosisMessages messages, IGuardianVisibility visibility) : IIntegrationEventHandler<HiddenPartShown>
{
    public async Task HandleAsync(HiddenPartShown e, CancellationToken ct)
    {
        if ((await visibility.GetShownAsync([e.PartId], ct)).Count > 0)
        {
            string page = $"/my-children/{e.StudentId}/diagnosis";
            await messages.ToGuardiansNewlyShownAsync(
                e.StudentId, K.DiagnosisPartShown, e.EducationalDiagnosisId is { } diagnosisId ? $"{page}/{diagnosisId}" : page, e.By, ct);
        }
    }
}

/// <summary>Not when nothing is asked any more: turned off, hidden or closed meanwhile.</summary>
internal sealed class GuardiansAskedQuestionsNotification(DiagnosisMessages messages, IGuardianVisibility visibility)
    : IIntegrationEventHandler<GuardiansAskedQuestions>
{
    public async Task HandleAsync(GuardiansAskedQuestions e, CancellationToken ct)
    {
        if (await visibility.AreQuestionsAskedAsync(e.EducationalDiagnosisId, ct))
        {
            await messages.ToGuardiansNewlyShownAsync(e.StudentId, K.QuestionsFromSchool, $"/my-children/{e.StudentId}", e.By, ct);
        }
    }
}

internal sealed class ReviewDateReachedNotification(SupervisorWorkMessages messages) : IIntegrationEventHandler<ReviewDateReached>
{
    public Task HandleAsync(ReviewDateReached e, CancellationToken ct) =>
        messages.TellAsync(
            e.StudentId, new WaitingWork(SupervisorWorkKind.ReviewDate, e.EducationalDiagnosisId),
            $"/diagnosis/educational-diagnoses/{e.EducationalDiagnosisId}", ct);
}

internal sealed class ReDiagnosisDueNotification(SupervisorWorkMessages messages) : IIntegrationEventHandler<ReDiagnosisDue>
{
    public Task HandleAsync(ReDiagnosisDue e, CancellationToken ct) =>
        messages.TellAsync(e.StudentId, new WaitingWork(SupervisorWorkKind.ReDiagnosisDue, e.StudentId), $"/diagnosis/students/{e.StudentId}", ct);
}

internal sealed class MedicalDiagnosisAddedNotification(SupervisorWorkMessages messages) : IIntegrationEventHandler<MedicalDiagnosisAddedAfterApproval>
{
    public Task HandleAsync(MedicalDiagnosisAddedAfterApproval e, CancellationToken ct) =>
        messages.TellAsync(
            e.StudentId, new WaitingWork(SupervisorWorkKind.AddedMedicalDiagnosis, e.EducationalDiagnosisId), $"/diagnosis/students/{e.StudentId}", ct, e.By);
}

internal sealed class SectionsLeftToReassignNotification(SupervisorWorkMessages messages) : IIntegrationEventHandler<SectionsLeftToReassign>
{
    public Task HandleAsync(SectionsLeftToReassign e, CancellationToken ct) =>
        messages.TellAsync(e.StudentId, new WaitingWork(SupervisorWorkKind.SectionsToReassign, e.StudentId), "/diagnosis/sections/to-reassign", ct, e.By);
}
