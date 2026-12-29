using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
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
        RuleFor(c => c.Kind).IsMedicalFileKind();
        RuleFor(c => c.Content).IsUploadedFile();
    }
}

/// <summary>Attaches one file, to a record in either state. What the file is, is read from its content.</summary>
internal sealed class AttachMedicalFileHandler(
    DiagnosisDbContext db, DiagnosisAccess access, MedicalDiagnosisReads reads, UncommittedFiles files, TimeProvider clock)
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

        MedicalFileKind kind = Enum.Parse<MedicalFileKind>(command.Kind!);
        Result<string> type = MedicalFileRules.TypeOf(command.Content, kind);
        if (type.IsFailure)
        {
            return type.Error;
        }

        string name = Uploads.NameOf(command.FileName, MedicalFileRules.Unnamed, MedicalFile.FileNameMaxLength);
        DateTimeOffset now = clock.GetUtcNow();
        if (kind == MedicalFileKind.Report)
        {
            db.Outbox().Enqueue(new SupervisorWorkChanged(Guid.CreateVersion7(), now, record.StudentId));
        }

        await db.SaveWithFileAsync(files, command.Content, type.Value!, key => db.MedicalFiles.Add(MedicalFile.Attach(
            record.Id, kind, name, type.Value!, command.Content.LongLength, key, access.UserId, now)), ct);
        return await reads.ItemAsync(record, may.MayOpenFiles, ct);
    }
}

/// <summary>Serves a file and logs who opened it.</summary>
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

        return await db.OpenLoggedAsync(files, MedicalFileOpening.Of(found.File.Id, access.UserId, clock.GetUtcNow()), found.File.StorageKey, ct) is { } content
            ? new MedicalFileContent(content, found.File.ContentType, found.File.FileName)
            : DiagnosisErrors.MedicalFileNotFound;
    }
}

/// <summary>Who opened a file, for the student's Supervisors, also from the time it was a guardian's upload that waited. For
/// anyone else, also who may open the file, there is no such log.</summary>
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

        Guid? upload = await db.GuardianUploads.Where(u => u.MedicalFileId == query.FileId).Select(u => (Guid?)u.Id).SingleOrDefaultAsync(ct);
        var openings = await db.MedicalFileOpenings.AsNoTracking()
            .Where(o => o.MedicalFileId == query.FileId || upload != null && o.GuardianUploadId == upload)
            .OrderByDescending(o => o.OpenedAt).ThenByDescending(o => o.Id)
            .Select(o => new { o.OpenedBy, o.OpenedAt }).ToListAsync(ct);
        IReadOnlyDictionary<Guid, DiagnosisActor> actors = await people.ActorsAsync(openings.Select(o => (Guid?)o.OpenedBy), ct);
        return openings.ConvertAll(o => new MedicalFileOpeningItem(actors.GetValueOrDefault(o.OpenedBy), o.OpenedAt));
    }
}
