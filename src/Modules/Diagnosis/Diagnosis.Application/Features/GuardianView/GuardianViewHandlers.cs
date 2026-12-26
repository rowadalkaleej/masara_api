using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using Catalog.Contracts.Rating;
using Diagnosis.Application.Features.MedicalDiagnoses;
using Diagnosis.Application.Features.Sections;
using Diagnosis.Contracts.GuardianView;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Contracts.Sections;
using Diagnosis.Domain;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.GuardianView;

// Being the child's guardian is the only thing that opens these, also for someone who works for the school. What they read
// comes from ShownToGuardian.

internal sealed class GetGuardianDiagnosisPageHandler(DiagnosisDbContext db, DiagnosisAccess access, PeopleReads people)
    : IQueryHandler<GetGuardianDiagnosisPageQuery, GuardianDiagnosisPage>
{
    public async Task<Result<GuardianDiagnosisPage>> HandleAsync(GetGuardianDiagnosisPageQuery query, CancellationToken ct = default)
    {
        if (!await access.IsOwnChildAsync(query.StudentId, ct))
        {
            return DiagnosisErrors.StudentNotFound;
        }

        StudentFacts? facts = await db.StudentFacts.AsNoTracking().SingleOrDefaultAsync(f => f.StudentId == query.StudentId, ct);
        List<MedicalDiagnosis> records = await db.ShownMedicalDiagnoses().AsNoTracking().Where(d => d.StudentId == query.StudentId)
            .OrderByDescending(d => d.EnteredAt).ThenByDescending(d => d.Id).ToListAsync(ct);
        Guid[] ids = [.. records.Select(r => r.Id)];
        ILookup<Guid, MedicalFile> files = (await db.ShownMedicalFiles().AsNoTracking().Where(f => ids.Contains(f.MedicalDiagnosisId))
            .OrderBy(f => f.AttachedAt).ThenBy(f => f.Id).ToListAsync(ct)).ToLookup(f => f.MedicalDiagnosisId);
        List<EducationalDiagnosis> approved = await db.ShownEducationalDiagnoses().AsNoTracking().Where(d => d.StudentId == query.StudentId)
            .OrderByDescending(d => d.ApprovedAt).ThenByDescending(d => d.Id).ToListAsync(ct);
        return new GuardianDiagnosisPage(
            (await people.StudentsAsync([query.StudentId], ct))[query.StudentId],
            new GuardianStudentFacts(facts?.NoorCategory, facts?.DisabilityCardNumber, facts?.DisabilityCardExpiry),
            [.. records.Select(r => ToRecord(r, files[r.Id]))],
            [.. approved.Select(d => new GuardianDiagnosisSummary(d.Id, d.Purpose.ToString(), d.ApprovedAt!.Value))]);
    }

    private static GuardianMedicalDiagnosis ToRecord(MedicalDiagnosis r, IEnumerable<MedicalFile> files) => new(
        r.Id,
        new CatalogName(r.DiagnosisId, r.DiagnosisCode, r.DiagnosisNameAr, r.DiagnosisNameEn),
        new CatalogName(r.CategoryId, r.CategoryCode, r.CategoryNameAr, r.CategoryNameEn),
        r.SubtypeCode is { } code ? new SubtypeName(code, r.SubtypeNameAr!, r.SubtypeNameEn!) : null,
        r.Severity?.ToString(), r.DiagnosedOn, r.BodyType?.ToString(), r.BodyName, r.ProfessionalName, r.ReportNumber, r.ReportDate, r.Recommendations,
        r.State.ToString(), r.EnteredAt,
        [.. files.Select(f => new GuardianMedicalFile(f.Id, f.Kind.ToString(), f.FileName, f.ContentType, f.SizeBytes, f.AttachedAt))]);
}

/// <summary>Serves a file and logs who opened it, in the same log as an opening by the staff. An upload that waits is no medical
/// file yet, so it is not found here.</summary>
internal sealed class OpenGuardianMedicalFileHandler(DiagnosisDbContext db, DiagnosisAccess access, IFileStorage files, TimeProvider clock)
    : ICommandHandler<OpenGuardianMedicalFileCommand, MedicalFileContent>
{
    public async Task<Result<MedicalFileContent>> HandleAsync(OpenGuardianMedicalFileCommand command, CancellationToken ct = default)
    {
        if (!await access.IsOwnChildAsync(command.StudentId, ct))
        {
            return DiagnosisErrors.StudentNotFound;
        }

        MedicalFile? file = await db.ShownMedicalFiles().AsNoTracking()
            .Where(f => f.Id == command.FileId && db.MedicalDiagnoses.Any(d => d.Id == f.MedicalDiagnosisId && d.StudentId == command.StudentId))
            .SingleOrDefaultAsync(ct);
        return file is not null && await db.OpenLoggedAsync(
            files, MedicalFileOpening.Of(file.Id, access.UserId, clock.GetUtcNow()), file.StorageKey, file.ContentType, file.FileName, ct) is { } content
                ? content : DiagnosisErrors.MedicalFileNotFound;
    }
}

internal sealed class GetGuardianDiagnosisHandler(
    DiagnosisDbContext db, DiagnosisAccess access, IQueryHandler<GetRatingScaleQuery, RatingScale> ratingScale)
    : IQueryHandler<GetGuardianDiagnosisQuery, GuardianDiagnosis>
{
    public async Task<Result<GuardianDiagnosis>> HandleAsync(GetGuardianDiagnosisQuery query, CancellationToken ct = default)
    {
        if (!await access.IsOwnChildAsync(query.StudentId, ct))
        {
            return DiagnosisErrors.StudentNotFound;
        }

        if (await db.ShownEducationalDiagnoses().AsNoTracking().SingleOrDefaultAsync(d => d.Id == query.EducationalDiagnosisId && d.StudentId == query.StudentId, ct)
            is not { } diagnosis)
        {
            return DiagnosisErrors.DiagnosisNotFound;
        }

        List<DiagnosisSection> sections = await SectionReads.OfDiagnoses(db.ShownSections().AsNoTracking(), [diagnosis.Id]).ToListAsync(ct);
        SectionRatingMeaning[] meanings =
            [.. (await ratingScale.HandleAsync(new GetRatingScaleQuery(), ct)).Value!.Meanings.Select(m => new SectionRatingMeaning(m.From, m.To, m.NameAr, m.NameEn))];
        return new GuardianDiagnosis(
            diagnosis.Id, diagnosis.Purpose.ToString(), diagnosis.StartedAt, diagnosis.ApprovedAt!.Value, SectionReads.NameOf(diagnosis.Category!),
            diagnosis.Degree, diagnosis.Recommendations, diagnosis.Outcome!,
            [.. sections.Select(s => ToSection(s, s.Results(diagnosis.WeakPointLine, diagnosis.ApprovedAgeInMonths!.Value), meanings))]);
    }

    private static GuardianSection ToSection(DiagnosisSection s, SectionResults results, IReadOnlyList<SectionRatingMeaning> meanings)
    {
        SectionSkillItem[] items = [.. s.CurrentItems];
        HashSet<Guid> weakPoints = [.. results.WeakPoints];
        return new GuardianSection(
            s.Id, SectionReads.DisciplineOf(s), s.Strengths, s.Needs, s.Observations, Shown(s.Note, s.IsNoteInternal),
            [.. s.CurrentTools.Select(t => new ToolResultItem(SectionReads.NameOf(t.Tool), t.AppliedOn, [.. t.Scores.Select(x => new ToolScoreItem(x.Name, x.Value))]))],
            [
                .. items.Select(i => new GuardianSectionItem(
                    i.Id, i.NameAr, i.NameEn, i.Type.ToString(), SectionReads.SkillAreaOf(i), SectionReads.UnitOf(i), i.Target, i.Direction?.ToString(),
                    i.Rating, i.Value, i.YesNo?.ToString(), Shown(i.Note, i.IsNoteInternal), weakPoints.Contains(i.SkillItemId),
                    i.Decision?.Decision.ToString(), Shown(i.Decision?.Note, i.Decision?.IsNoteInternal == true))),
            ],
            [
                .. results.SkillAreas.Select(a => new SkillAreaResult(SectionReads.SkillAreaOf(items.First(i => i.SkillAreaId == a.SkillAreaId)), a.Percentage)),
            ],
            [
                .. s.Checklists.OrderBy(c => c.AddedAt).ThenBy(c => c.Id).Select(c => new GuardianChecklist(
                    new ChecklistName(c.NameAr, c.NameEn),
                    [.. results.ChecklistSections.Where(p => p.ChecklistId == c.ChecklistId).Select(p => new ChecklistSectionResult(NameOf(p, items), p.Percentage))])),
            ],
            meanings);
    }

    private static string? Shown(string? note, bool isInternal) => isInternal ? null : note;

    private static ChecklistName NameOf(ChecklistSectionPercentage section, IEnumerable<SectionSkillItem> items)
    {
        SectionItemPlace place = items.SelectMany(i => i.Places).First(p => p.ChecklistId == section.ChecklistId && p.SectionKey == section.Section);
        return new ChecklistName(place.SectionAr, place.SectionEn);
    }
}
