using BuildingBlocks.Events;
using BuildingBlocks.Pagination;
using Diagnosis.Contracts;
using Identity.Contracts.Users;
using Notifications.Contracts;
using Students.Contracts;
using K = Notifications.Contracts.NotificationTemplateKeys;

namespace Notifications.Application.Features;

/// <summary>Messages about the Diagnosis module (diagnosis plan A7): staff get the evaluation work, branch
/// verifiers the suspected diagnoses and due re-evaluations, parents the questionnaire and shared results. The
/// text names the student and the discipline or diagnosis, never scores or notes.</summary>
internal sealed class DiagnosisMessages(IStudentDirectory students, IUserDirectory users, INotificationSender sender)
{
    /// <summary>The permission of the people who confirm diagnoses in a branch (DX5).</summary>
    private const string Verify = "diagnosis.records.verify";

    private static readonly Dictionary<string, (string Ar, string En)> Disciplines = new(StringComparer.Ordinal)
    {
        ["Psychology"] = ("النفسي", "psychology"),
        ["SpeechLanguage"] = ("النطق والتخاطب", "speech and language"),
        ["OccupationalTherapy"] = ("العلاج الوظيفي", "occupational therapy"),
        ["PhysicalTherapy"] = ("العلاج الطبيعي", "physical therapy"),
        ["SpecialEducation"] = ("التربية الخاصة", "special education"),
        ["SubjectTeacher"] = ("معلم المادة", "subject teacher"),
        ["Behaviour"] = ("السلوك", "behaviour"),
    };

    public async Task SendAsync(IReadOnlyCollection<Guid> to, Guid studentId, string key, string link, CancellationToken ct,
        Action<Dictionary<string, string>>? more = null)
    {
        if (to.Count == 0 || (await students.GetAsync([studentId], ct)).SingleOrDefault() is not { } student)
        {
            return;
        }

        Dictionary<string, string> data = new()
        {
            ["studentAr"] = student.FullNameAr,
            ["studentEn"] = student.FullNameEn ?? student.FullNameAr,
            ["number"] = student.StudentNumber,
        };
        more?.Invoke(data);
        await sender.SendAsync(to, key, data, studentId, link, ct);
    }

    public async Task ToGuardiansAsync(Guid studentId, string key, CancellationToken ct) =>
        await SendAsync(await students.GetGuardianUsersAsync(studentId, ct), studentId, key, $"/my-children/{studentId}", ct);

    /// <summary>Everyone holding the verify permission through a role assigned in the branch.</summary>
    public async Task<IReadOnlyCollection<Guid>> VerifiersAsync(Guid branchId, CancellationToken ct)
    {
        List<Guid> ids = [];
        for (int page = 1; ; page++)
        {
            PageResponse<UserSummary> batch = await users.SearchBranchHoldersAsync(branchId, Verify, null, page, 100, ct);
            ids.AddRange(batch.Items.Select(u => u.Id));
            if (ids.Count >= batch.TotalCount || batch.Items.Count == 0)
            {
                return ids;
            }
        }
    }

    public static void Discipline(Dictionary<string, string> data, string discipline)
    {
        (string ar, string en) = Disciplines.GetValueOrDefault(discipline, (discipline, discipline));
        data["disciplineAr"] = ar;
        data["disciplineEn"] = en;
    }
}

internal sealed class EvaluationSectionAssignedNotification(DiagnosisMessages messages) : IIntegrationEventHandler<EvaluationSectionAssigned>
{
    public Task HandleAsync(EvaluationSectionAssigned e, CancellationToken ct) =>
        messages.SendAsync([e.AssigneeId], e.StudentId, K.EvaluationSectionAssigned, $"/diagnosis/evaluations/{e.EvaluationId}", ct,
            data => DiagnosisMessages.Discipline(data, e.Discipline));
}

internal sealed class EvaluationSectionReturnedNotification(DiagnosisMessages messages) : IIntegrationEventHandler<EvaluationSectionReturned>
{
    public Task HandleAsync(EvaluationSectionReturned e, CancellationToken ct) =>
        messages.SendAsync([e.AssigneeId], e.StudentId, K.EvaluationSectionReturned, $"/diagnosis/evaluations/{e.EvaluationId}", ct, data =>
        {
            DiagnosisMessages.Discipline(data, e.Discipline);
            data["reason"] = e.Reason;
        });
}

internal sealed class EvaluationSubmittedNotification(DiagnosisMessages messages) : IIntegrationEventHandler<EvaluationSubmitted>
{
    public Task HandleAsync(EvaluationSubmitted e, CancellationToken ct) =>
        e.StartedBy is { } by
            ? messages.SendAsync([by], e.StudentId, K.EvaluationSubmitted, $"/diagnosis/evaluations/{e.EvaluationId}", ct)
            : Task.CompletedTask;
}

internal sealed class SuspectedDiagnosisRecordedNotification(DiagnosisMessages messages) : IIntegrationEventHandler<SuspectedDiagnosisRecorded>
{
    public async Task HandleAsync(SuspectedDiagnosisRecorded e, CancellationToken ct) =>
        await messages.SendAsync(await messages.VerifiersAsync(e.BranchId, ct), e.StudentId, K.SuspectedDiagnosisRecorded,
            $"/students/{e.StudentId}?tab=diagnosis", ct, data =>
            {
                data["diagnosisAr"] = e.DiagnosisNameAr;
                data["diagnosisEn"] = e.DiagnosisNameEn;
            });
}

internal sealed class ReevaluationDueNotification(DiagnosisMessages messages) : IIntegrationEventHandler<ReevaluationDue>
{
    public async Task HandleAsync(ReevaluationDue e, CancellationToken ct) =>
        await messages.SendAsync(await messages.VerifiersAsync(e.BranchId, ct), e.StudentId, K.ReevaluationDue,
            $"/students/{e.StudentId}?tab=diagnosis", ct, data =>
            {
                data["diagnosisAr"] = e.DiagnosisNameAr;
                data["diagnosisEn"] = e.DiagnosisNameEn;
                data["date"] = e.DueOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            });
}

internal sealed class ParentQuestionnaireNotification(DiagnosisMessages messages) : IIntegrationEventHandler<ParentQuestionnaireOpened>
{
    public Task HandleAsync(ParentQuestionnaireOpened e, CancellationToken ct) => messages.ToGuardiansAsync(e.StudentId, K.ParentQuestionnaire, ct);
}

/// <summary>Parents hear of an approved evaluation only when the supervisor shared something with them (E6).</summary>
internal sealed class EvaluationSharedNotification(DiagnosisMessages messages) : IIntegrationEventHandler<EvaluationApproved>
{
    public Task HandleAsync(EvaluationApproved e, CancellationToken ct) =>
        e.ParentVisibility == "None" ? Task.CompletedTask : messages.ToGuardiansAsync(e.StudentId, K.EvaluationShared, ct);
}
