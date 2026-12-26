using Diagnosis.Contracts.SupervisorWork;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.Referrals;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Application.Features;

/// <summary>Whether a date was reached is not asked of the clock again: the reminder that is kept for the date says it.</summary>
internal sealed class SupervisorWork(DiagnosisDbContext db, DiagnosisAccess access) : ISupervisorWork
{
    public async Task<IReadOnlyCollection<WaitingWork>> GetWaitingAsync(Guid studentId, CancellationToken ct = default)
    {
        List<Guid> referrals = await db.Referrals.Where(r => r.StudentId == studentId && r.State == ReferralState.Submitted).Select(r => r.Id).ToListAsync(ct);
        List<Guid> uploads = await db.GuardianUploads.Where(u => u.StudentId == studentId && u.AcceptedAt == null).Select(u => u.Id).ToListAsync(ct);
        List<Guid> reports = await db.MedicalDiagnosesMissingReport
            .Where(d => d.StudentId == studentId && db.ReportReminders.Any(r => r.MedicalDiagnosisId == d.Id && r.ExpectedOn == d.ReportExpectedOn))
            .Select(d => d.Id).ToListAsync(ct);
        return
        [
            .. referrals.Select(id => new WaitingWork(SupervisorWorkKind.Referral, id)),
            .. uploads.Select(id => new WaitingWork(SupervisorWorkKind.GuardianUpload, id)),
            .. reports.Select(id => new WaitingWork(SupervisorWorkKind.ExpectedReport, id)),
            .. await db.OpenEducationalDiagnoses.AsNoTracking().SingleOrDefaultAsync(d => d.StudentId == studentId, ct) is { } open
                ? await OfOpenAsync(open, ct) : await ToStartAgainAsync(studentId, ct),
        ];
    }

    private async Task<IReadOnlyCollection<WaitingWork>> OfOpenAsync(EducationalDiagnosis open, CancellationToken ct)
    {
        List<WaitingWork> waiting = [];
        if (open.State == EducationalDiagnosisState.Submitted)
        {
            waiting.Add(new WaitingWork(SupervisorWorkKind.SubmittedDiagnosis, open.Id));
        }

        List<Guid> assignees = await db.GivenSections.Where(g => g.StudentId == open.StudentId).Select(g => g.Section.AssigneeId!.Value).Distinct().ToListAsync(ct);
        if ((await access.OnCareTeamsAsync([.. assignees.Select(a => (open.StudentId, a))], ct)).Count < assignees.Count)
        {
            waiting.Add(new WaitingWork(SupervisorWorkKind.SectionsToReassign, open.StudentId));
        }

        return waiting;
    }

    private async Task<IReadOnlyCollection<WaitingWork>> ToStartAgainAsync(Guid studentId, CancellationToken ct)
    {
        List<WaitingWork> waiting = [];
        if (await db.LatestApprovedDiagnoses.Where(d => d.StudentId == studentId)
            .Select(d => new { d.Id, IsReviewDue = db.ReviewReminders.Any(r => r.EducationalDiagnosisId == d.Id) }).SingleOrDefaultAsync(ct) is { } last)
        {
            waiting.Add(new WaitingWork(SupervisorWorkKind.AddedMedicalDiagnosis, last.Id));
            if (last.IsReviewDue)
            {
                waiting.Add(new WaitingWork(SupervisorWorkKind.ReviewDate, last.Id));
            }
        }

        if (await db.ReDiagnosisDueDates.AnyAsync(
            d => d.StudentId == studentId && db.ReDiagnosisReminders.Any(r => r.StudentId == d.StudentId && r.DueOn == d.DueOn), ct))
        {
            waiting.Add(new WaitingWork(SupervisorWorkKind.ReDiagnosisDue, studentId));
        }

        return waiting;
    }
}
