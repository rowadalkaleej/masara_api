using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using Diagnosis.Contracts;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.MedicalDiagnoses;

internal sealed class AttachMedicalFileValidator : AbstractValidator<AttachMedicalFileCommand>
{
    public AttachMedicalFileValidator()
    {
        RuleFor(c => c.Kind).NotEmpty();
        RuleFor(c => c.Kind).Must(EnumNames.Has<MedicalFileKind>).WithErrorCode(ValidationErrorCodes.Invalid);
        RuleFor(c => c.Content).NotEmpty().OverridePropertyName("file");
    }
}

/// <summary>Attaches one file, to a record in either state. What the file is, is read from its content.</summary>
internal sealed class AttachMedicalFileHandler(
    DiagnosisDbContext db, DiagnosisAccess access, MedicalDiagnosisReads reads, IFileStorage files, TimeProvider clock)
    : ICommandHandler<AttachMedicalFileCommand, MedicalDiagnosisItem>
{
    public async Task<Result<MedicalDiagnosisItem>> HandleAsync(AttachMedicalFileCommand command, CancellationToken ct = default)
    {
        if (await db.MedicalDiagnoses.AsNoTracking().SingleOrDefaultAsync(d => d.Id == command.MedicalDiagnosisId, ct) is not { } record
            || await access.ToMedicalDiagnosesAsync(record.StudentId, ct) is not { Access: not StudentAccess.None } may)
        {
            return DiagnosisErrors.MedicalDiagnosisNotFound;
        }

        if (!may.MayAdd)
        {
            return DiagnosisErrors.MedicalDiagnosisSupervisorOnly;
        }

        if (command.Content.Length > AttachMedicalFileCommand.MaxBytes)
        {
            return DiagnosisErrors.MedicalFileTooLarge;
        }

        MedicalFileKind kind = Enum.Parse<MedicalFileKind>(command.Kind!);
        if (TypeOf(command.Content) is not { } contentType)
        {
            return DiagnosisErrors.MedicalFileType;
        }

        if (contentType == WorkbookContentSniffer.Xlsx && kind != MedicalFileKind.AssessmentReport)
        {
            return DiagnosisErrors.ExcelOnlyForAssessmentReport;
        }

        string name = Uploads.NameOf(command.FileName, "file", MedicalFile.FileNameMaxLength);
        await db.SaveWithFileAsync(files, command.Content, contentType, key => db.MedicalFiles.Add(MedicalFile.Attach(
            record.Id, kind, name, contentType, command.Content.LongLength, key, access.UserId, clock.GetUtcNow())), ct);
        return await reads.ItemAsync(record, may.MayOpenFiles, ct);
    }

    private static string? TypeOf(byte[] content) =>
        DocumentContentSniffer.Detect(content.AsSpan(0, Math.Min(content.Length, DocumentContentSniffer.HeaderLength)))
            ?? (WorkbookContentSniffer.IsWorkbook(content) ? WorkbookContentSniffer.Xlsx : null);
}

/// <summary>Serves a file and logs who opened it. The log is written first: without it nothing is served. When the file turns
/// out not to be in the storage, the failure takes the log entry back with the transaction.</summary>
internal sealed class OpenMedicalFileHandler(DiagnosisDbContext db, DiagnosisAccess access, IFileStorage files, TimeProvider clock)
    : ICommandHandler<OpenMedicalFileCommand, MedicalFileContent>
{
    public async Task<Result<MedicalFileContent>> HandleAsync(OpenMedicalFileCommand command, CancellationToken ct = default)
    {
        var found = await db.MedicalFiles.AsNoTracking().Where(f => f.Id == command.FileId)
            .Join(db.MedicalDiagnoses, f => f.MedicalDiagnosisId, d => d.Id, (f, d) => new { File = f, d.StudentId })
            .SingleOrDefaultAsync(ct);
        if (found is null || !(await access.ToMedicalDiagnosesAsync(found.StudentId, ct)).MayOpenFiles)
        {
            return DiagnosisErrors.MedicalFileNotFound;
        }

        db.MedicalFileOpenings.Add(MedicalFileOpening.Of(found.File.Id, access.UserId, clock.GetUtcNow()));
        await db.SaveChangesAsync(ct);
        return await files.OpenReadAsync(found.File.StorageKey, ct) is { } stored
            ? new MedicalFileContent(stored.Content, found.File.ContentType, found.File.FileName)
            : DiagnosisErrors.MedicalFileNotFound;
    }
}

/// <summary>Who opened a file, for the student's Supervisors. For anyone else, also who may open the file, there is no such
/// log.</summary>
internal sealed class ListMedicalFileOpeningsHandler(DiagnosisDbContext db, DiagnosisAccess access, PeopleReads people)
    : IQueryHandler<ListMedicalFileOpeningsQuery, IReadOnlyList<MedicalFileOpeningItem>>
{
    public async Task<Result<IReadOnlyList<MedicalFileOpeningItem>>> HandleAsync(ListMedicalFileOpeningsQuery query, CancellationToken ct = default)
    {
        Guid? student = await db.MedicalFiles.Where(f => f.Id == query.FileId)
            .Join(db.MedicalDiagnoses, f => f.MedicalDiagnosisId, d => d.Id, (f, d) => (Guid?)d.StudentId).SingleOrDefaultAsync(ct);
        if (student is not { } studentId || !await access.SupervisesAsync(studentId, ct))
        {
            return DiagnosisErrors.MedicalFileNotFound;
        }

        List<MedicalFileOpening> openings = await db.MedicalFileOpenings.AsNoTracking().Where(o => o.MedicalFileId == query.FileId)
            .OrderByDescending(o => o.OpenedAt).ThenByDescending(o => o.Id).ToListAsync(ct);
        IReadOnlyDictionary<Guid, DiagnosisActor> actors = await people.ActorsAsync(openings.Select(o => (Guid?)o.OpenedBy), ct);
        return openings.ConvertAll(o => new MedicalFileOpeningItem(actors[o.OpenedBy], o.OpenedAt));
    }
}
