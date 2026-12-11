using BuildingBlocks.Behaviors;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Pagination;
using Configuration.Contracts.Settings;
using Diagnosis.Contracts;
using Diagnosis.Contracts.Records;
using Diagnosis.Domain;
using Diagnosis.Domain.Definitions;
using Diagnosis.Domain.Records;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Diagnosis.Application.Features.Records;

internal sealed class ListStudentDiagnosesHandler(DiagnosisDbContext db, DiagnosisAccess access, StudentDiagnosisReads reads)
    : IQueryHandler<ListStudentDiagnosesQuery, IReadOnlyList<StudentDiagnosisItem>>
{
    public async Task<Result<IReadOnlyList<StudentDiagnosisItem>>> HandleAsync(ListStudentDiagnosesQuery query, CancellationToken ct = default)
    {
        if (await access.StudentAsync(query.StudentId, ct) is not { } student)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        List<StudentDiagnosis> records = await db.StudentDiagnoses.AsNoTracking().Include(s => s.History).Include(s => s.Attachments)
            .Where(s => s.StudentId == query.StudentId).OrderByDescending(s => s.IsPrimary).ThenBy(s => s.CreatedAt).ToListAsync(ct);
        return Result.Success(await reads.MapAsync(records, student.Rights.Limited, ct));
    }
}

internal sealed class GetStudentDiagnosisHandler(DiagnosisAccess access, StudentDiagnosisReads reads) : IQueryHandler<GetStudentDiagnosisQuery, StudentDiagnosisItem>
{
    public async Task<Result<StudentDiagnosisItem>> HandleAsync(GetStudentDiagnosisQuery query, CancellationToken ct = default)
    {
        if (await access.StudentAsync(query.StudentId, ct) is not { } student)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        return await reads.FindAsync(query.StudentId, query.Id, ct) is { } record
            ? (await reads.MapAsync([record], student.Rights.Limited, ct))[0]
            : DiagnosisErrors.RecordNotFound;
    }
}

/// <summary>Records a diagnosis (DX5): Suspected or Under assessment. With only <c>records.suggest</c> (a teacher,
/// DX20) Suspected only; a suspected diagnosis tells the branch's supervisors.</summary>
internal sealed class RecordStudentDiagnosisHandler(DiagnosisDbContext db, DiagnosisAccess access, StudentDiagnosisReads reads, TimeProvider clock)
    : ICommandHandler<RecordStudentDiagnosisCommand, StudentDiagnosisItem>
{
    public async Task<Result<StudentDiagnosisItem>> HandleAsync(RecordStudentDiagnosisCommand command, CancellationToken ct = default)
    {
        if (await access.StudentAsync(command.StudentId, ct) is not { } student || !(student.Rights.CanManage || student.Rights.CanSuggest))
        {
            return DiagnosisErrors.StudentNotFound;
        }

        DiagnosisStatus status = DiagnosisStatus.Suspected;
        if (command.Status is not null && (!Enums.TryParse(command.Status, out status) || status is not (DiagnosisStatus.Suspected or DiagnosisStatus.UnderAssessment)))
        {
            return DiagnosisErrors.StatusMove;
        }

        if (!student.Rights.CanManage && status != DiagnosisStatus.Suspected)
        {
            return DiagnosisErrors.SuggestOnly;
        }

        if (await db.Diagnoses.AsNoTracking().SingleOrDefaultAsync(d => d.Id == command.Input.DiagnosisId && d.IsActive, ct) is not { } definition)
        {
            return DiagnosisErrors.DiagnosisNotFound;
        }

        if (await db.StudentDiagnoses.AnyAsync(s => s.StudentId == command.StudentId && s.DiagnosisId == definition.Id
            && s.Status != DiagnosisStatus.RuledOut && s.Status != DiagnosisStatus.NoLongerApplies, ct))
        {
            return DiagnosisErrors.RecordDuplicate;
        }

        Result<Details> details = await reads.CheckAsync(command.Input, definition, command.StudentId, null, ct);
        if (details.IsFailure)
        {
            return details.Error;
        }

        DateTimeOffset now = clock.GetUtcNow();
        var record = StudentDiagnosis.Record(command.StudentId, student.BranchId, definition.Id, status, access.UserId, now);
        Apply(record, details.Value!);
        db.StudentDiagnoses.Add(record);
        if (status == DiagnosisStatus.Suspected)
        {
            db.Outbox().Enqueue(new SuspectedDiagnosisRecorded(Guid.CreateVersion7(), now, record.Id, student.StudentId, student.BranchId, definition.NameAr, definition.NameEn));
        }

        await db.SaveChangesAsync(ct);
        return (await reads.MapAsync([record], student.Rights.Limited, ct))[0];
    }

    internal static void Apply(StudentDiagnosis record, Details d) =>
        record.SetDetails(d.Report, d.SubtypeIds, d.Severities, d.Values, d.Tests, d.PartOfIds, d.CausedById);
}

internal sealed class UpdateStudentDiagnosisHandler(DiagnosisDbContext db, DiagnosisAccess access, StudentDiagnosisReads reads)
    : ICommandHandler<UpdateStudentDiagnosisCommand, StudentDiagnosisItem>
{
    public async Task<Result<StudentDiagnosisItem>> HandleAsync(UpdateStudentDiagnosisCommand command, CancellationToken ct = default)
    {
        if (await access.StudentAsync(command.StudentId, ct) is not { Rights.CanManage: true } student)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        if (await reads.FindAsync(command.StudentId, command.Id, ct) is not { } record)
        {
            return DiagnosisErrors.RecordNotFound;
        }

        if (command.ExpectedVersion is { } v && v != record.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        if (record.IsClosed)
        {
            return DiagnosisErrors.RecordLocked;
        }

        DiagnosisDefinition definition = await db.Diagnoses.AsNoTracking().SingleAsync(d => d.Id == record.DiagnosisId, ct);
        Result<Details> details = await reads.CheckAsync(command.Input with { DiagnosisId = record.DiagnosisId }, definition, command.StudentId, record.Id, ct);
        if (details.IsFailure)
        {
            return details.Error;
        }

        RecordStudentDiagnosisHandler.Apply(record, details.Value!);
        if (record.Status == DiagnosisStatus.Confirmed && !StudentDiagnosisReads.CanConfirm(record, definition))
        {
            return DiagnosisErrors.ConfirmIncomplete;
        }

        await db.SaveChangesAsync(ct);
        return (await reads.MapAsync([record], student.Rights.Limited, ct))[0];
    }
}

/// <summary>Moves the status (DX5, DX6): confirming needs <c>records.verify</c> and a complete record; ruling out and
/// "no longer applies" need a reason.</summary>
internal sealed class ChangeDiagnosisStatusHandler(DiagnosisDbContext db, DiagnosisAccess access, StudentDiagnosisReads reads, TimeProvider clock)
    : ICommandHandler<ChangeDiagnosisStatusCommand, StudentDiagnosisItem>
{
    public async Task<Result<StudentDiagnosisItem>> HandleAsync(ChangeDiagnosisStatusCommand command, CancellationToken ct = default)
    {
        if (await access.StudentAsync(command.StudentId, ct) is not { } student || !(student.Rights.CanManage || student.Rights.CanVerify))
        {
            return DiagnosisErrors.StudentNotFound;
        }

        if (await reads.FindAsync(command.StudentId, command.Id, ct) is not { } record)
        {
            return DiagnosisErrors.RecordNotFound;
        }

        if (!Enums.TryParse(command.To, out DiagnosisStatus to) || !record.CanMoveTo(to))
        {
            return DiagnosisErrors.StatusMove;
        }

        if (to == DiagnosisStatus.Confirmed)
        {
            if (!student.Rights.CanVerify)
            {
                return DiagnosisErrors.StatusMove;
            }

            DiagnosisDefinition definition = await db.Diagnoses.AsNoTracking().SingleAsync(d => d.Id == record.DiagnosisId, ct);
            if (!StudentDiagnosisReads.CanConfirm(record, definition))
            {
                return DiagnosisErrors.ConfirmIncomplete;
            }
        }
        else if (!student.Rights.CanManage)
        {
            return DiagnosisErrors.StatusMove;
        }

        if (to is DiagnosisStatus.RuledOut or DiagnosisStatus.NoLongerApplies && string.IsNullOrWhiteSpace(command.Reason))
        {
            return DiagnosisErrors.ReasonRequired;
        }

        if ((command.Reason?.Length ?? 0) > DiagnosisStatusChange.ReasonMaxLength)
        {
            return DiagnosisErrors.RecordInvalid;
        }

        record.MoveTo(to, command.Reason, access.UserId, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return (await reads.MapAsync([record], student.Rights.Limited, ct))[0];
    }
}

/// <summary>DX8: one primary diagnosis per student, a confirmed one.</summary>
internal sealed class SetPrimaryDiagnosisHandler(DiagnosisDbContext db, DiagnosisAccess access, StudentDiagnosisReads reads)
    : ICommandHandler<SetPrimaryDiagnosisCommand, StudentDiagnosisItem>
{
    public async Task<Result<StudentDiagnosisItem>> HandleAsync(SetPrimaryDiagnosisCommand command, CancellationToken ct = default)
    {
        if (await access.StudentAsync(command.StudentId, ct) is not { Rights.CanManage: true } student)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        if (await reads.FindAsync(command.StudentId, command.Id, ct) is not { } record)
        {
            return DiagnosisErrors.RecordNotFound;
        }

        if (command.Primary && record.Status != DiagnosisStatus.Confirmed)
        {
            return DiagnosisErrors.PrimaryNotConfirmed;
        }

        if (command.Primary)
        {
            foreach (StudentDiagnosis other in await db.StudentDiagnoses.Where(s => s.StudentId == command.StudentId && s.IsPrimary && s.Id != record.Id).ToListAsync(ct))
            {
                other.SetPrimary(false);
            }

            // The partial unique index allows one primary: clear the old one first.
            await db.SaveChangesAsync(ct);
        }

        record.SetPrimary(command.Primary);
        await db.SaveChangesAsync(ct);
        return (await reads.MapAsync([record], student.Rights.Limited, ct))[0];
    }
}

/// <summary>DX17: a re-diagnosis is a new record (Under assessment) that replaces the confirmed one, which no longer
/// applies; both are kept.</summary>
internal sealed class ReevaluateDiagnosisHandler(DiagnosisDbContext db, DiagnosisAccess access, StudentDiagnosisReads reads, TimeProvider clock)
    : ICommandHandler<ReevaluateDiagnosisCommand, StudentDiagnosisItem>
{
    public async Task<Result<StudentDiagnosisItem>> HandleAsync(ReevaluateDiagnosisCommand command, CancellationToken ct = default)
    {
        if (await access.StudentAsync(command.StudentId, ct) is not { Rights.CanManage: true } student)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        if (await reads.FindAsync(command.StudentId, command.Id, ct) is not { } record)
        {
            return DiagnosisErrors.RecordNotFound;
        }

        if (record.Status != DiagnosisStatus.Confirmed)
        {
            return DiagnosisErrors.StatusMove;
        }

        DateTimeOffset now = clock.GetUtcNow();
        string reason = string.IsNullOrWhiteSpace(command.Reason) ? "Re-evaluation" : command.Reason.Trim();
        record.MoveTo(DiagnosisStatus.NoLongerApplies, reason, access.UserId, now);
        var next = StudentDiagnosis.Record(record.StudentId, student.BranchId, record.DiagnosisId, DiagnosisStatus.UnderAssessment, access.UserId, now, record.Id);
        next.SetDetails(
            new DiagnosisReport(record.ClassificationSystem, record.ClassificationCode, null, null, null, null, null, null, null, null, null, null, null, null, null, null),
            record.SubtypeIds, [], [], [], record.PartOfIds, record.CausedById);
        db.StudentDiagnoses.Add(next);
        await db.SaveChangesAsync(ct);
        return (await reads.MapAsync([next], student.Rights.Limited, ct))[0];
    }
}

/// <summary>Deletes a record entered by mistake; a confirmed diagnosis is closed instead (no longer applies).</summary>
internal sealed class DeleteStudentDiagnosisHandler(DiagnosisDbContext db, DiagnosisAccess access, StudentDiagnosisReads reads, IFileStorage files, AfterCommit afterCommit)
    : ICommandHandler<DeleteStudentDiagnosisCommand>
{
    public async Task<Result> HandleAsync(DeleteStudentDiagnosisCommand command, CancellationToken ct = default)
    {
        if (await access.StudentAsync(command.StudentId, ct) is not { Rights.CanManage: true })
        {
            return DiagnosisErrors.StudentNotFound;
        }

        if (await reads.FindAsync(command.StudentId, command.Id, ct) is not { } record)
        {
            return DiagnosisErrors.RecordNotFound;
        }

        if (record.Status is not (DiagnosisStatus.Suspected or DiagnosisStatus.UnderAssessment)
            || await db.StudentDiagnoses.AnyAsync(s => s.ReplacesId == record.Id || s.CausedById == record.Id, ct))
        {
            return DiagnosisErrors.RecordLocked;
        }

        string[] keys = [.. record.Attachments.Select(a => a.StorageKey)];
        db.StudentDiagnoses.Remove(record);
        await db.SaveChangesAsync(ct);
        foreach (string key in keys)
        {
            afterCommit.Add(() => files.DeleteAsync(key, CancellationToken.None));
        }

        return Result.Success();
    }
}

/// <summary>Report files (DX7): PDF, JPEG or PNG by content, up to the size setting; read only through the checked
/// endpoint.</summary>
internal sealed class UploadAttachmentHandler(
    DiagnosisDbContext db, DiagnosisAccess access, StudentDiagnosisReads reads, IFileStorage files, ISettingsReader settings, TimeProvider clock)
    : ICommandHandler<UploadAttachmentCommand, AttachmentItem>
{
    public async Task<Result<AttachmentItem>> HandleAsync(UploadAttachmentCommand command, CancellationToken ct = default)
    {
        if (await access.StudentAsync(command.StudentId, ct) is not { } student || !(student.Rights.CanManage || student.Rights.CanVerify))
        {
            return DiagnosisErrors.StudentNotFound;
        }

        if (await reads.FindAsync(command.StudentId, command.Id, ct) is not { } record)
        {
            return DiagnosisErrors.RecordNotFound;
        }

        if (!DiagnosisAttachment.Kinds.Contains(command.Kind))
        {
            return DiagnosisErrors.AttachmentKind;
        }

        int maxMegabytes = await settings.GetEffectiveAsync<int>(DiagnosisSettings.AttachmentMaxMegabytes, SettingScope.ForBranch(student.BranchId), ct);
        if (command.Content.LongLength > maxMegabytes * 1024L * 1024L)
        {
            return DiagnosisErrors.FileTooLarge;
        }

        if (command.Content.Length == 0
            || DocumentContentSniffer.Detect(command.Content.AsSpan(0, Math.Min(command.Content.Length, DocumentContentSniffer.HeaderLength))) is not { } contentType)
        {
            return DiagnosisErrors.FileType;
        }

        string name = Path.GetFileName(command.FileName ?? string.Empty).Trim();
        name = string.IsNullOrEmpty(name) ? "file" : name[..Math.Min(name.Length, 200)];
        using MemoryStream content = new(command.Content, writable: false);
        string key = await files.SaveAsync(content, contentType, ct);
        DiagnosisAttachment attachment = record.Attach(command.Kind, name, contentType, command.Content.LongLength, key, access.UserId, clock.GetUtcNow());
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await files.DeleteAsync(key, CancellationToken.None);
            throw;
        }

        return new AttachmentItem(attachment.Id, attachment.Kind, attachment.FileName, attachment.ContentType, attachment.SizeBytes, attachment.UploadedAt, attachment.UploadedBy);
    }
}

internal sealed class GetAttachmentHandler(DiagnosisDbContext db, DiagnosisAccess access, IFileStorage files) : IQueryHandler<GetAttachmentQuery, AttachmentFile>
{
    public async Task<Result<AttachmentFile>> HandleAsync(GetAttachmentQuery query, CancellationToken ct = default)
    {
        if (await access.StudentAsync(query.StudentId, ct) is not { Rights.CanViewAttachments: true })
        {
            return DiagnosisErrors.AttachmentNotFound;
        }

        DiagnosisAttachment? attachment = await db.Attachments.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == query.AttachmentId && a.StudentDiagnosisId == query.Id && a.StudentId == query.StudentId, ct);
        if (attachment is null || await files.OpenReadAsync(attachment.StorageKey, ct) is not { } stored)
        {
            return DiagnosisErrors.AttachmentNotFound;
        }

        return new AttachmentFile(stored.Content, attachment.ContentType, attachment.FileName);
    }
}

internal sealed class DeleteAttachmentHandler(DiagnosisDbContext db, DiagnosisAccess access, StudentDiagnosisReads reads, IFileStorage files, AfterCommit afterCommit)
    : ICommandHandler<DeleteAttachmentCommand>
{
    public async Task<Result> HandleAsync(DeleteAttachmentCommand command, CancellationToken ct = default)
    {
        if (await access.StudentAsync(command.StudentId, ct) is not { Rights.CanManage: true })
        {
            return DiagnosisErrors.StudentNotFound;
        }

        if (await reads.FindAsync(command.StudentId, command.Id, ct) is not { } record
            || record.Attachments.SingleOrDefault(a => a.Id == command.AttachmentId) is not { } attachment)
        {
            return DiagnosisErrors.AttachmentNotFound;
        }

        if (record.Status == DiagnosisStatus.Confirmed && attachment.Kind == "Report" && record.Attachments.Count(a => a.Kind == "Report") == 1)
        {
            return DiagnosisErrors.ConfirmIncomplete;
        }

        record.Detach(attachment);
        db.Attachments.Remove(attachment);
        await db.SaveChangesAsync(ct);
        afterCommit.Add(() => files.DeleteAsync(attachment.StorageKey, CancellationToken.None));
        return Result.Success();
    }
}

internal sealed class GetDisabilityProfileHandler(DiagnosisDbContext db, DiagnosisAccess access) : IQueryHandler<GetDisabilityProfileQuery, Contracts.Records.DisabilityProfile>
{
    public async Task<Result<Contracts.Records.DisabilityProfile>> HandleAsync(GetDisabilityProfileQuery query, CancellationToken ct = default)
    {
        if (await access.StudentAsync(query.StudentId, ct) is not { Rights.Limited: false })
        {
            return DiagnosisErrors.StudentNotFound;
        }

        Domain.Records.DisabilityProfile? p = await db.Profiles.AsNoTracking().SingleOrDefaultAsync(x => x.StudentId == query.StudentId, ct);
        return Map(query.StudentId, p);
    }

    internal static Contracts.Records.DisabilityProfile Map(Guid studentId, Domain.Records.DisabilityProfile? p) =>
        new(studentId, p?.NoorCategoryId, p?.DisabilityCardNumber, p?.DisabilityCardExpiry, p?.FamilyHistory, p?.FamilyHistoryRelation, p?.ChronicConditions,
            p?.Version ?? 0);
}

internal sealed class SetDisabilityProfileHandler(DiagnosisDbContext db, DiagnosisAccess access, TimeProvider clock)
    : ICommandHandler<SetDisabilityProfileCommand, Contracts.Records.DisabilityProfile>
{
    public async Task<Result<Contracts.Records.DisabilityProfile>> HandleAsync(SetDisabilityProfileCommand command, CancellationToken ct = default)
    {
        if (await access.StudentAsync(command.StudentId, ct) is not { Rights.CanManage: true })
        {
            return DiagnosisErrors.StudentNotFound;
        }

        DisabilityProfileInput input = command.Input;
        if (input.NoorCategoryId is { } noor && !await db.NoorCategories.AnyAsync(n => n.Id == noor && n.IsActive, ct))
        {
            return DiagnosisErrors.NoorCategoryInvalid;
        }

        if ((input.DisabilityCardNumber?.Length ?? 0) > 50 || (input.FamilyHistoryRelation?.Length ?? 0) > 200 || (input.ChronicConditions?.Length ?? 0) > 2000)
        {
            return DiagnosisErrors.RecordInvalid;
        }

        Domain.Records.DisabilityProfile? profile = await db.Profiles.SingleOrDefaultAsync(p => p.StudentId == command.StudentId, ct);
        if (profile is null)
        {
            profile = Domain.Records.DisabilityProfile.Create(command.StudentId);
            db.Profiles.Add(profile);
        }

        profile.Set(input.NoorCategoryId, input.DisabilityCardNumber, input.DisabilityCardExpiry, input.FamilyHistory, input.FamilyHistoryRelation,
            input.ChronicConditions, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return GetDisabilityProfileHandler.Map(command.StudentId, profile);
    }
}

/// <summary>Students by diagnosis in a branch (A8): the student's current branch (moved with the student), paged in the database.</summary>
internal sealed class DiagnosedStudentsHandler(DiagnosisDbContext db, IStudentDirectory students) : IQueryHandler<DiagnosedStudentsQuery, PageResponse<DiagnosedStudentItem>>
{
    public async Task<Result<PageResponse<DiagnosedStudentItem>>> HandleAsync(DiagnosedStudentsQuery query, CancellationToken ct = default)
    {
        IQueryable<StudentDiagnosis> rows = db.StudentDiagnoses.AsNoTracking().Where(s => s.CurrentBranchId == query.BranchId);
        if (query.DiagnosisId is { } diagnosis)
        {
            rows = rows.Where(s => s.DiagnosisId == diagnosis);
        }

        if (query.CategoryId is { } category)
        {
            List<Guid> tree = [category];
            List<(Guid Id, Guid? ParentId)> all = [.. (await db.Categories.AsNoTracking().Select(c => new { c.Id, c.ParentId }).ToListAsync(ct)).Select(c => (c.Id, c.ParentId))];
            for (int i = 0; i < tree.Count; i++)
            {
                tree.AddRange(all.Where(c => c.ParentId == tree[i]).Select(c => c.Id));
            }

            rows = rows.Where(s => db.Diagnoses.Any(d => d.Id == s.DiagnosisId && tree.Contains(d.CategoryId)));
        }

        if (query.Status is not null)
        {
            if (!Enums.TryParse(query.Status, out DiagnosisStatus status))
            {
                return DiagnosisErrors.StatusMove;
            }

            rows = rows.Where(s => s.Status == status);
        }
        else
        {
            rows = rows.Where(s => s.Status != DiagnosisStatus.RuledOut && s.Status != DiagnosisStatus.NoLongerApplies);
        }

        if (query.PrimaryOnly)
        {
            rows = rows.Where(s => s.IsPrimary);
        }

        int page = Math.Max(1, query.Page);
        int size = Math.Clamp(query.PageSize, 1, PageResponse<DiagnosedStudentItem>.MaxPageSize);
        int total = await rows.CountAsync(ct);
        List<StudentDiagnosis> items = await rows.OrderBy(s => s.StudentId).ThenByDescending(s => s.IsPrimary).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PageResponse<DiagnosedStudentItem>(await ReportRows.MapAsync(db, students, items, ct), page, size, total);
    }
}

internal sealed class ReevaluationDueHandler(DiagnosisDbContext db, IStudentDirectory students, TimeProvider clock)
    : IQueryHandler<ReevaluationDueQuery, IReadOnlyList<DiagnosedStudentItem>>
{
    public async Task<Result<IReadOnlyList<DiagnosedStudentItem>>> HandleAsync(ReevaluationDueQuery query, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        DateOnly until = today.AddDays(Math.Clamp(query.WithinDays, 0, 365));
        List<StudentDiagnosis> items = await db.StudentDiagnoses.AsNoTracking()
            .Where(s => s.CurrentBranchId == query.BranchId && s.Status == DiagnosisStatus.Confirmed
                && (s.ReevaluateOn != null && s.ReevaluateOn <= until || s.ReportValidUntil != null && s.ReportValidUntil <= until))
            .OrderBy(s => s.ReevaluateOn ?? s.ReportValidUntil).Take(500).ToListAsync(ct);
        return Result.Success(await ReportRows.MapAsync(db, students, items, ct));
    }
}

internal static class ReportRows
{
    public static async Task<IReadOnlyList<DiagnosedStudentItem>> MapAsync(DiagnosisDbContext db, IStudentDirectory students, IReadOnlyList<StudentDiagnosis> items, CancellationToken ct)
    {
        var people = (await students.GetAsync(items.Select(i => i.StudentId).Distinct(), ct)).ToDictionary(s => s.Id);
        Guid[] ids = [.. items.Select(i => i.DiagnosisId).Distinct()];
        Dictionary<Guid, DiagnosisDefinition> definitions = await db.Diagnoses.AsNoTracking().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
        return [.. items.Where(i => people.ContainsKey(i.StudentId)).Select(i => new DiagnosedStudentItem(
            i.StudentId, people[i.StudentId].StudentNumber, people[i.StudentId].FullNameAr, people[i.StudentId].FullNameEn, i.Id, i.DiagnosisId,
            definitions[i.DiagnosisId].NameAr, definitions[i.DiagnosisId].NameEn, i.Status.ToString(), i.IsPrimary, i.DiagnosedOn, i.ReevaluateOn, i.ReportValidUntil))];
    }
}
