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
        List<Guid> reports = await db.MedicalDiagnosesMissingReport
            .Where(d => d.StudentId == studentId && db.ReportReminders.Any(r => r.MedicalDiagnosisId == d.Id && r.ExpectedOn == d.ReportExpectedOn))
            .Select(d => d.Id).ToListAsync(ct);
        return
        [
            .. (await GetSinceAsync([studentId], ct)).Select(w => new WaitingWork(w.Kind, w.SubjectId)),
            .. reports.Select(id => new WaitingWork(SupervisorWorkKind.ExpectedReport, id)),
            .. await db.OpenEducationalDiagnoses.AsNoTracking().SingleOrDefaultAsync(d => d.StudentId == studentId, ct) is { } open
                ? await OfOpenAsync(open, ct) : await ToStartAgainAsync(studentId, ct),
        ];
    }

    public async Task<IReadOnlyList<WaitingWorkSince>> GetSinceAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default)
    {
        // A re-diagnosis that was started is what the last two ask for.
        IQueryable<Guid> open = db.OpenEducationalDiagnoses.Select(d => d.StudentId);
        return
        [
            .. await db.Referrals.Where(r => studentIds.Contains(r.StudentId) && r.State == ReferralState.Submitted)
                .Select(r => new WaitingWorkSince(SupervisorWorkKind.Referral, r.Id, r.StudentId, r.SentAt)).ToListAsync(ct),
            .. await db.GuardianUploads.Where(u => studentIds.Contains(u.StudentId) && u.AcceptedAt == null)
                .Select(u => new WaitingWorkSince(SupervisorWorkKind.GuardianUpload, u.Id, u.StudentId, u.UploadedAt)).ToListAsync(ct),
            .. await db.OpenEducationalDiagnoses.Where(d => studentIds.Contains(d.StudentId) && d.State == EducationalDiagnosisState.Submitted)
                .Select(d => new WaitingWorkSince(SupervisorWorkKind.SubmittedDiagnosis, d.Id, d.StudentId, d.SubmittedAt!.Value)).ToListAsync(ct),
            .. await db.LatestApprovedDiagnoses.Where(d => studentIds.Contains(d.StudentId) && !open.Contains(d.StudentId))
                .Join(db.ReviewReminders, d => d.Id, r => r.EducationalDiagnosisId,
                    (d, r) => new WaitingWorkSince(SupervisorWorkKind.ReviewDate, d.Id, d.StudentId, r.RemindedAt)).ToListAsync(ct),
            .. await db.ReDiagnosisDueDates.Where(d => studentIds.Contains(d.StudentId) && !open.Contains(d.StudentId))
                .Join(db.ReDiagnosisReminders, d => new { d.StudentId, On = d.DueOn }, r => new { r.StudentId, On = (DateOnly?)r.DueOn },
                    (d, r) => new WaitingWorkSince(SupervisorWorkKind.ReDiagnosisDue, d.StudentId, d.StudentId, r.RemindedAt)).ToListAsync(ct),
        ];
    }

    private async Task<IReadOnlyCollection<WaitingWork>> OfOpenAsync(EducationalDiagnosis open, CancellationToken ct)
    {
        List<Guid> assignees = await db.GivenSections.Where(g => g.StudentId == open.StudentId).Select(g => g.Section.AssigneeId!.Value).Distinct().ToListAsync(ct);
        return (await access.OnCareTeamsAsync([.. assignees.Select(a => (open.StudentId, a))], ct)).Count < assignees.Count
            ? [new WaitingWork(SupervisorWorkKind.SectionsToReassign, open.StudentId)] : [];
    }

    private async Task<IReadOnlyCollection<WaitingWork>> ToStartAgainAsync(Guid studentId, CancellationToken ct) =>
    [
        .. (await db.LatestApprovedDiagnoses.Where(d => d.StudentId == studentId).Select(d => d.Id).ToListAsync(ct))
            .Select(id => new WaitingWork(SupervisorWorkKind.AddedMedicalDiagnosis, id)),
    ];
}
