using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.GuardianView;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Domain.Sections;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Infrastructure.Persistence;

/// <summary>The one rule of which parts of a diagnosis a guardian sees: those that are not hidden and are in nothing hidden, and
/// of the educational diagnoses only the Approved ones. Whose guardian asks is for the caller to check.</summary>
internal static class ShownToGuardian
{
    public static IQueryable<MedicalDiagnosis> ShownMedicalDiagnoses(this DiagnosisDbContext db) =>
        db.MedicalDiagnoses.Where(d => !db.HiddenParts.Any(h => h.ShownAt == null && h.MedicalDiagnosisId == d.Id));

    public static IQueryable<MedicalFile> ShownMedicalFiles(this DiagnosisDbContext db) =>
        db.MedicalFiles.Where(f => !db.HiddenParts.Any(h =>
            h.ShownAt == null && (h.MedicalFileId == f.Id || h.MedicalDiagnosisId == f.MedicalDiagnosisId)));

    public static IQueryable<EducationalDiagnosis> ShownEducationalDiagnoses(this DiagnosisDbContext db) =>
        db.EducationalDiagnoses.Where(d => d.State == EducationalDiagnosisState.Approved
            && !db.HiddenParts.Any(h => h.ShownAt == null && h.EducationalDiagnosisId == d.Id));

    public static IQueryable<DiagnosisSection> ShownSections(this DiagnosisDbContext db) =>
        db.SectionsNotHidden().Where(s => db.EducationalDiagnoses.Any(d => d.Id == s.EducationalDiagnosisId && d.State == EducationalDiagnosisState.Approved));

    /// <summary>In whatever state the diagnosis is: for the parent items, which are asked before the guardian sees a section.</summary>
    public static IQueryable<DiagnosisSection> SectionsNotHidden(this DiagnosisDbContext db) =>
        db.Sections.Where(s => !db.HiddenParts.Any(h => h.ShownAt == null && (h.SectionId == s.Id || h.EducationalDiagnosisId == s.EducationalDiagnosisId)));

    /// <summary>The parent items the guardians are asked now, answered or not: those chosen in an open diagnosis that are still on
    /// a section, when nothing hides it.</summary>
    public static IQueryable<ParentItem> AskedItems(this DiagnosisDbContext db)
    {
        IQueryable<EducationalDiagnosis> open = db.OpenEducationalDiagnoses;
        IQueryable<DiagnosisSection> notHidden = db.SectionsNotHidden();
        return db.ParentItems.Where(i => i.IsChosen && open.Any(d => d.Id == i.EducationalDiagnosisId)
            && db.SectionItems.Any(s => s.Id == i.SectionItemId && s.RemovedAt == null && notHidden.Any(n => n.Id == s.SectionId)));
    }

    /// <summary>Those of the parts that are hidden themselves. A part of something hidden is not among them for that alone.</summary>
    public static async Task<IReadOnlySet<Guid>> HiddenAsync(this DiagnosisDbContext db, IReadOnlyCollection<Guid> partIds, CancellationToken ct)
    {
        List<HiddenPart> hidden = partIds.Count == 0 ? [] : await db.HiddenOf(partIds).AsNoTracking().ToListAsync(ct);
        return hidden.Select(h => (h.MedicalDiagnosisId ?? h.MedicalFileId ?? h.EducationalDiagnosisId ?? h.SectionId)!.Value).ToHashSet();
    }

    /// <summary>What hides these parts now.</summary>
    public static IQueryable<HiddenPart> HiddenOf(this DiagnosisDbContext db, IReadOnlyCollection<Guid> partIds) =>
        db.HiddenParts.Where(h => h.ShownAt == null
            && (partIds.Contains(h.MedicalDiagnosisId!.Value) || partIds.Contains(h.MedicalFileId!.Value)
                || partIds.Contains(h.EducationalDiagnosisId!.Value) || partIds.Contains(h.SectionId!.Value)));
}
