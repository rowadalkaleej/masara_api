using BuildingBlocks.Concurrency;
using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Catalog.Contracts.MedicalDiagnoses;
using Diagnosis.Contracts;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.MedicalDiagnoses;

internal static class GuardianUploadItems
{
    public static GuardianUploadItem ForGuardian(Guid id, string fileName, long sizeBytes, DateTimeOffset uploadedAt, DateTimeOffset? acceptedAt) =>
        new(id, fileName, sizeBytes, uploadedAt, acceptedAt is null ? "Waiting" : "Accepted", acceptedAt);
}

internal sealed class SendGuardianUploadValidator : AbstractValidator<SendGuardianUploadCommand>
{
    public SendGuardianUploadValidator() => RuleFor(c => c.Content).IsUploadedFile();
}

internal sealed class SendGuardianUploadHandler(DiagnosisDbContext db, DiagnosisAccess access, UncommittedFiles files, TimeProvider clock)
    : ICommandHandler<SendGuardianUploadCommand, GuardianUploadItem>
{
    public async Task<Result<GuardianUploadItem>> HandleAsync(SendGuardianUploadCommand command, CancellationToken ct = default)
    {
        if (!await access.IsOwnChildAsync(command.StudentId, ct))
        {
            return DiagnosisErrors.StudentNotFound;
        }

        Result<string> type = MedicalFileRules.TypeOf(command.Content, kind: null);
        if (type.IsFailure)
        {
            return type.Error;
        }

        GuardianUpload? upload = null;
        string name = Uploads.NameOf(command.FileName, MedicalFileRules.Unnamed, MedicalFile.FileNameMaxLength);
        await db.SaveWithFileAsync(files, command.Content, type.Value!, key =>
        {
            DateTimeOffset now = clock.GetUtcNow();
            upload = GuardianUpload.Send(command.StudentId, name, type.Value!, command.Content.LongLength, key, access.UserId, now);
            db.GuardianUploads.Add(upload);
            db.Outbox().Enqueue(new GuardianReportUploaded(Guid.CreateVersion7(), now, upload.Id, upload.StudentId, upload.UploadedBy));
        }, ct);
        return GuardianUploadItems.ForGuardian(upload!.Id, upload.FileName, upload.SizeBytes, upload.UploadedAt, upload.AcceptedAt);
    }
}

internal sealed class ListMyGuardianUploadsHandler(DiagnosisDbContext db, DiagnosisAccess access)
    : IQueryHandler<ListMyGuardianUploadsQuery, IReadOnlyList<GuardianUploadItem>>
{
    public async Task<Result<IReadOnlyList<GuardianUploadItem>>> HandleAsync(ListMyGuardianUploadsQuery query, CancellationToken ct = default)
    {
        if (!await access.IsOwnChildAsync(query.StudentId, ct))
        {
            return DiagnosisErrors.StudentNotFound;
        }

        Guid me = access.UserId;
        return await db.GuardianUploads.Where(u => u.StudentId == query.StudentId && u.UploadedBy == me)
            .OrderByDescending(u => u.UploadedAt).ThenByDescending(u => u.Id)
            .Select(u => GuardianUploadItems.ForGuardian(u.Id, u.FileName, u.SizeBytes, u.UploadedAt, u.AcceptedAt)).ToListAsync(ct);
    }
}

/// <summary>The upload, tracked, for a Supervisor of the student: 403 for whoever else reads the student's diagnosis, 404 for
/// everyone else, the guardian who sent it too.</summary>
internal sealed class GuardianUploadAccess(DiagnosisDbContext db, DiagnosisAccess access)
{
    public async Task<Result<GuardianUpload>> FindAsync(Guid id, CancellationToken ct)
    {
        if (await db.GuardianUploads.SingleOrDefaultAsync(u => u.Id == id, ct) is not { } upload)
        {
            return DiagnosisErrors.UploadNotFound;
        }

        return await access.RefusalAsync(upload.StudentId, DiagnosisErrors.UploadNotFound, DiagnosisErrors.MedicalDiagnosisSupervisorOnly, ct) is { } refusal
            ? refusal : upload;
    }
}

internal sealed class ListWaitingUploadsHandler(DiagnosisDbContext db, DiagnosisAccess access, PeopleReads people)
    : IQueryHandler<ListWaitingUploadsQuery, IReadOnlyList<WaitingUploadItem>>
{
    public async Task<Result<IReadOnlyList<WaitingUploadItem>>> HandleAsync(ListWaitingUploadsQuery query, CancellationToken ct = default)
    {
        if (await access.RefusalAsync(query.StudentId, DiagnosisErrors.StudentNotFound, DiagnosisErrors.MedicalDiagnosisSupervisorOnly, ct) is { } refusal)
        {
            return refusal;
        }

        var waiting = await db.GuardianUploads.Where(u => u.StudentId == query.StudentId && u.AcceptedAt == null)
            .OrderBy(u => u.UploadedAt).ThenBy(u => u.Id)
            .Select(u => new { u.Id, u.FileName, u.ContentType, u.SizeBytes, u.UploadedBy, u.UploadedAt, u.Version }).ToListAsync(ct);
        IReadOnlyDictionary<Guid, DiagnosisActor> actors = await people.ActorsAsync(waiting.Select(u => (Guid?)u.UploadedBy), ct);
        return waiting.ConvertAll(u => new WaitingUploadItem(
            u.Id, u.FileName, u.ContentType, u.SizeBytes, actors.GetValueOrDefault(u.UploadedBy), u.UploadedAt, u.Version));
    }
}

/// <summary>Serves the file and logs who opened it, also from a page that still shows an upload somebody accepted meanwhile:
/// the log is that of the medical file then.</summary>
internal sealed class OpenGuardianUploadHandler(
    DiagnosisDbContext db, GuardianUploadAccess uploads, DiagnosisAccess access, IFileStorage files, TimeProvider clock)
    : ICommandHandler<OpenGuardianUploadCommand, MedicalFileContent>
{
    public async Task<Result<MedicalFileContent>> HandleAsync(OpenGuardianUploadCommand command, CancellationToken ct = default)
    {
        Result<GuardianUpload> found = await uploads.FindAsync(command.Id, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        GuardianUpload upload = found.Value!;
        return await db.OpenLoggedAsync(files, MedicalFileOpening.OfUpload(upload.Id, access.UserId, clock.GetUtcNow()), upload.StorageKey, ct) is { } content
            ? new MedicalFileContent(content, upload.ContentType, upload.FileName)
            : DiagnosisErrors.UploadNotFound;
    }
}

internal sealed class AcceptGuardianUploadValidator : AbstractValidator<AcceptGuardianUploadCommand>
{
    public AcceptGuardianUploadValidator(DiagnosisDbContext db, TodayReads today)
    {
        RuleFor(c => c.Kind).IsMedicalFileKind();

        // With both given the handler refuses the choice, whatever is in the new one.
        RuleFor(c => c.NewMedicalDiagnosis!).SetValidator(c => MedicalDiagnosisInputRules.Validator(ct => TodayAsync(c.Id, ct)))
            .When(c => c.NewMedicalDiagnosis is not null && c.MedicalDiagnosisId is null);

        async Task<DateOnly> TodayAsync(Guid uploadId, CancellationToken ct) => await today.ForStudentAsync(
            await db.GuardianUploads.Where(u => u.Id == uploadId).Select(u => u.StudentId).SingleOrDefaultAsync(ct), ct);
    }
}

/// <summary>Accepts the upload as a file of a medical diagnosis. A new diagnosis, its file and the acceptance are saved together
/// or not at all.</summary>
internal sealed class AcceptGuardianUploadHandler(
    DiagnosisDbContext db, GuardianUploadAccess uploads, DiagnosisAccess access, IMedicalDiagnosisDirectory catalog, MedicalDiagnosisReads reads,
    TimeProvider clock) : ICommandHandler<AcceptGuardianUploadCommand, MedicalDiagnosisItem>
{
    public async Task<Result<MedicalDiagnosisItem>> HandleAsync(AcceptGuardianUploadCommand command, CancellationToken ct = default)
    {
        Result<GuardianUpload> found = await uploads.FindAsync(command.Id, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (command.MedicalDiagnosisId is null == command.NewMedicalDiagnosis is null)
        {
            return DiagnosisErrors.UploadChooseRecord;
        }

        // Before the version: only an acceptance changes an upload, so whoever knows an older one is told that.
        GuardianUpload upload = found.Value!;
        if (upload.AcceptedAt is not null)
        {
            return DiagnosisErrors.UploadAlreadyAccepted;
        }

        if (command.ExpectedVersion is { } expected && expected != upload.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        DateTimeOffset now = clock.GetUtcNow();
        Result<MedicalDiagnosis> chosen = command.NewMedicalDiagnosis is { } input
            ? await catalog.EnterAsync(upload.StudentId, input, access.UserId, now, ct)
            : await FindRecordAsync(command.MedicalDiagnosisId!.Value, upload.StudentId, ct);
        if (chosen.IsFailure)
        {
            return chosen.Error;
        }

        MedicalDiagnosis record = chosen.Value!;
        Result<MedicalFile> accepted = upload.Accept(record.Id, Enum.Parse<MedicalFileKind>(command.Kind!), access.UserId, now);
        if (accepted.IsFailure)
        {
            return accepted.Error;
        }

        if (command.NewMedicalDiagnosis is not null)
        {
            await db.AddRecordAsync(record, ct);
        }

        db.MedicalFiles.Add(accepted.Value!);
        db.Outbox().Enqueue(new GuardianReportAccepted(Guid.CreateVersion7(), now, upload.Id, upload.StudentId, upload.UploadedBy));
        db.Outbox().Enqueue(new SupervisorWorkChanged(Guid.CreateVersion7(), now, upload.StudentId));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another Supervisor accepted it at the same moment. The upload is the only row this save changes.
            return DiagnosisErrors.UploadAlreadyAccepted;
        }

        return await reads.ItemForSupervisorAsync(record, ct);
    }

    private async Task<Result<MedicalDiagnosis>> FindRecordAsync(Guid id, Guid studentId, CancellationToken ct) =>
        await db.MedicalDiagnoses.SingleOrDefaultAsync(d => d.Id == id && d.StudentId == studentId, ct) is { } record
            ? record : DiagnosisErrors.MedicalDiagnosisNotFound;
}
