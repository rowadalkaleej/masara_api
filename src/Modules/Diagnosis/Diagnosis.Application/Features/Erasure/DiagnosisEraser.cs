using BuildingBlocks.Erasure;
using BuildingBlocks.Persistence;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Application.Features.Erasure;

/// <summary>The whole module is the medical part: it stays as it is until that goes.</summary>
internal sealed class DiagnosisEraser(DiagnosisDbContext db) : IStudentEraser
{
    public async Task EraseAsync(StudentErasure erasure, CancellationToken ct)
    {
        await AmbientTransactions.EnlistAsync(db, ct);
        Guid student = erasure.StudentId;
        IQueryable<Guid> diagnoses = db.EducationalDiagnoses.Where(d => d.StudentId == student).Select(d => d.Id);
        IQueryable<Guid> sections = db.Sections.Where(s => diagnoses.Contains(s.EducationalDiagnosisId)).Select(s => s.Id);
        foreach (string centre in await db.OutsideReports.Where(r => sections.Contains(r.SectionId)).Select(r => r.CentreName).Distinct().ToListAsync(ct))
        {
            erasure.Received(RecipientKind.OutsideCentre, centre);
        }

        if (!erasure.Medical)
        {
            erasure.KeepsLogOf(DiagnosisDbContext.Schema);
            return;
        }

        IQueryable<Guid> items = db.SectionItems.Where(i => sections.Contains(i.SectionId)).Select(i => i.Id);
        IQueryable<Guid> records = db.MedicalDiagnoses.Where(d => d.StudentId == student).Select(d => d.Id);
        IQueryable<Guid> files = db.MedicalFiles.Where(f => records.Contains(f.MedicalDiagnosisId)).Select(f => f.Id);
        IQueryable<Guid> uploads = db.GuardianUploads.Where(u => u.StudentId == student).Select(u => u.Id);

        erasure.Removed(await diagnoses.ToListAsync(ct));
        erasure.Removed(await sections.ToListAsync(ct));
        erasure.Removed(await records.ToListAsync(ct));
        erasure.Removed(await db.Referrals.Where(r => r.StudentId == student).Select(r => r.Id).ToListAsync(ct));
        erasure.RemovedFiles(await db.OutsideReports.Where(r => sections.Contains(r.SectionId)).Select(r => r.StorageKey).ToListAsync(ct));
        erasure.RemovedFiles(await db.Consents.Where(c => diagnoses.Contains(c.EducationalDiagnosisId)).Select(c => c.StorageKey).ToListAsync(ct));
        erasure.RemovedFiles(await db.GuardianUploads.Where(u => u.StudentId == student).Select(u => u.StorageKey).ToListAsync(ct));
        erasure.RemovedFiles(await db.MedicalFiles.Where(f => records.Contains(f.MedicalDiagnosisId)).Select(f => f.StorageKey).ToListAsync(ct));

        // The database takes nothing along here, so what names a row goes before it.
        await db.HiddenParts.Where(h => diagnoses.Contains(h.EducationalDiagnosisId!.Value) || sections.Contains(h.SectionId!.Value)
            || records.Contains(h.MedicalDiagnosisId!.Value) || files.Contains(h.MedicalFileId!.Value)).ExecuteDeleteAsync(ct);
        await db.OutsideReportOpenings.Where(o => db.OutsideReports.Any(r => r.Id == o.OutsideReportId && sections.Contains(r.SectionId))).ExecuteDeleteAsync(ct);
        await db.OutsideReports.Where(r => sections.Contains(r.SectionId)).ExecuteDeleteAsync(ct);
        await db.ConsentOpenings.Where(o => db.Consents.Any(c => c.Id == o.ConsentId && diagnoses.Contains(c.EducationalDiagnosisId))).ExecuteDeleteAsync(ct);
        await db.Consents.Where(c => diagnoses.Contains(c.EducationalDiagnosisId)).ExecuteDeleteAsync(ct);
        await db.ParentItems.Where(p => diagnoses.Contains(p.EducationalDiagnosisId)).ExecuteDeleteAsync(ct);
        await db.ParentItemsRequests.Where(p => diagnoses.Contains(p.EducationalDiagnosisId)).ExecuteDeleteAsync(ct);
        await db.Set<Domain.Sections.ItemDecision>().Where(d => items.Contains(d.SectionItemId)).ExecuteDeleteAsync(ct);
        await db.Set<Domain.Sections.ItemProposal>().Where(p => items.Contains(p.SectionItemId)).ExecuteDeleteAsync(ct);
        await db.Set<Domain.Sections.SectionItemPlace>().Where(p => items.Contains(p.SectionItemId)).ExecuteDeleteAsync(ct);
        await db.SectionItems.Where(i => sections.Contains(i.SectionId)).ExecuteDeleteAsync(ct);
        await db.SectionChecklists.Where(c => sections.Contains(c.SectionId)).ExecuteDeleteAsync(ct);
        await db.ToolResults.Where(r => sections.Contains(r.SectionId)).ExecuteDeleteAsync(ct);
        await db.Sections.Where(s => diagnoses.Contains(s.EducationalDiagnosisId)).ExecuteDeleteAsync(ct);

        await db.MedicalFileOpenings.Where(o => files.Contains(o.MedicalFileId!.Value) || uploads.Contains(o.GuardianUploadId!.Value)).ExecuteDeleteAsync(ct);
        await db.GuardianUploads.Where(u => u.StudentId == student).ExecuteDeleteAsync(ct);
        await db.MedicalFiles.Where(f => records.Contains(f.MedicalDiagnosisId)).ExecuteDeleteAsync(ct);
        await db.ReportReminders.Where(r => records.Contains(r.MedicalDiagnosisId)).ExecuteDeleteAsync(ct);
        await db.MedicalDiagnoses.Where(d => d.StudentId == student).ExecuteDeleteAsync(ct);

        await db.ReviewReminders.Where(r => diagnoses.Contains(r.EducationalDiagnosisId)).ExecuteDeleteAsync(ct);
        await db.ReDiagnosisReminders.Where(r => r.StudentId == student).ExecuteDeleteAsync(ct);
        await db.ReDiagnosisDueDates.Where(d => d.StudentId == student).ExecuteDeleteAsync(ct);
        await DeleteDiagnosesAsync(student, ct);
        await db.Referrals.Where(r => r.StudentId == student).ExecuteDeleteAsync(ct);
        await db.CareTeamMembers.Where(m => m.StudentId == student).ExecuteDeleteAsync(ct);
        await db.StudentFacts.Where(f => f.StudentId == student).ExecuteDeleteAsync(ct);
    }

    /// <summary>A diagnosis names the one before it, so the last one goes first.</summary>
    private async Task DeleteDiagnosesAsync(Guid student, CancellationToken ct)
    {
        IQueryable<EducationalDiagnosis> last = db.EducationalDiagnoses
            .Where(d => d.StudentId == student && !db.EducationalDiagnoses.Any(next => next.PreviousDiagnosisId == d.Id));
        while (await last.ExecuteDeleteAsync(ct) > 0)
        {
        }
    }
}
