using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using Diagnosis.Contracts;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Contracts.Sections;
using Diagnosis.Domain;
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.Sections;

internal sealed class SaveOutsideReportValidator : AbstractValidator<SaveOutsideReportCommand>
{
    public SaveOutsideReportValidator() => RuleFor(c => c.CentreName).MaximumLength(OutsideReport.CentreNameMaxLength);
}

/// <summary>Files the report of an outside licensed centre on a section. A new file replaces the one there is, which stays as
/// history; without a file only the centre is corrected.</summary>
internal sealed class SaveOutsideReportHandler(
    DiagnosisDbContext db, SectionReads sections, DiagnosisAccess access, IFileStorage files, TimeProvider clock)
    : ICommandHandler<SaveOutsideReportCommand, SectionDetails>
{
    public async Task<Result<SectionDetails>> HandleAsync(SaveOutsideReportCommand command, CancellationToken ct = default)
    {
        Result<FoundSection> found = await sections.FindToChangeAsync(command.Id, SectionRight.Supervise, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (string.IsNullOrWhiteSpace(command.CentreName))
        {
            return DiagnosisErrors.OutsideCentreRequired;
        }

        DiagnosisSection section = found.Value!.Section;
        OutsideReport? current = await sections.OutsideReportOf(section.Id).SingleOrDefaultAsync(ct);
        if (command.Content is not { } content)
        {
            if (current is null)
            {
                return DiagnosisErrors.OutsideReportRequired;
            }

            current.NameCentre(command.CentreName);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            if (content.Length > SaveOutsideReportCommand.MaxBytes)
            {
                return DiagnosisErrors.ConsentFileTooLarge;
            }

            if (DocumentContentSniffer.Detect(content.AsSpan(0, Math.Min(content.Length, DocumentContentSniffer.HeaderLength))) is not { } contentType)
            {
                return DiagnosisErrors.ConsentFileType;
            }

            // First, because a section has one current report at a time.
            DateTimeOffset now = clock.GetUtcNow();
            current?.Replace(now);
            await db.SaveChangesAsync(ct);
            string name = Uploads.NameOf(command.FileName, "report", OutsideReport.FileNameMaxLength);
            await db.SaveWithFileAsync(files, content, contentType, key => db.OutsideReports.Add(OutsideReport.Attach(
                section.Id, command.CentreName, name, contentType, content.LongLength, key, access.UserId, now)), ct);
        }

        await db.RenewVersionAsync(section, ct);
        return await sections.DetailsAsync(found.Value, ct);
    }
}

/// <summary>Serves the report and logs who opened it, the log first, as for a medical file. For someone who may not open it
/// there is no such file.</summary>
internal sealed class OpenOutsideReportHandler(DiagnosisDbContext db, SectionReads sections, DiagnosisAccess access, IFileStorage files, TimeProvider clock)
    : ICommandHandler<OpenOutsideReportCommand, OutsideReportContent>
{
    public async Task<Result<OutsideReportContent>> HandleAsync(OpenOutsideReportCommand command, CancellationToken ct = default)
    {
        Result<FoundSection> found = await sections.FindAsync(command.Id, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (!SectionReads.MayOpenOutsideReport(found.Value!)
            || await sections.OutsideReportOf(command.Id).AsNoTracking().SingleOrDefaultAsync(ct) is not { } report)
        {
            return DiagnosisErrors.SectionNotFound;
        }

        db.OutsideReportOpenings.Add(OutsideReportOpening.Of(report.Id, access.UserId, clock.GetUtcNow()));
        await db.SaveChangesAsync(ct);
        return await files.OpenReadAsync(report.StorageKey, ct) is { } stored
            ? new OutsideReportContent(stored.Content, report.ContentType, report.FileName)
            : DiagnosisErrors.SectionNotFound;
    }
}

/// <summary>Who opened the reports of a section, also those that were replaced, for the student's Supervisors. For anyone else,
/// also who may open the report, there is no such log.</summary>
internal sealed class ListOutsideReportOpeningsHandler(DiagnosisDbContext db, DiagnosisAccess access, PeopleReads people)
    : IQueryHandler<ListOutsideReportOpeningsQuery, IReadOnlyList<MedicalFileOpeningItem>>
{
    public async Task<Result<IReadOnlyList<MedicalFileOpeningItem>>> HandleAsync(ListOutsideReportOpeningsQuery query, CancellationToken ct = default)
    {
        Guid? student = await db.Sections.Where(s => s.Id == query.SectionId)
            .Join(db.EducationalDiagnoses, s => s.EducationalDiagnosisId, d => d.Id, (_, d) => (Guid?)d.StudentId).SingleOrDefaultAsync(ct);
        if (student is not { } studentId || !await access.SupervisesAsync(studentId, ct))
        {
            return DiagnosisErrors.SectionNotFound;
        }

        List<OutsideReportOpening> openings = await db.OutsideReportOpenings.AsNoTracking()
            .Where(o => db.OutsideReports.Any(r => r.Id == o.OutsideReportId && r.SectionId == query.SectionId))
            .OrderByDescending(o => o.OpenedAt).ThenByDescending(o => o.Id).ToListAsync(ct);
        IReadOnlyDictionary<Guid, DiagnosisActor> actors = await people.ActorsAsync(openings.Select(o => (Guid?)o.OpenedBy), ct);
        return openings.ConvertAll(o => new MedicalFileOpeningItem(actors[o.OpenedBy], o.OpenedAt));
    }
}
