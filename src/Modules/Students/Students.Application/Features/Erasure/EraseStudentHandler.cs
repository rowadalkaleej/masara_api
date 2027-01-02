using BuildingBlocks.Behaviors;
using BuildingBlocks.Erasure;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Identity.Contracts.Parents;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Application.Features.Students;
using Students.Contracts.Erasure;
using Students.Domain;
using Students.Domain.Erasure;
using Students.Domain.Students;
using Students.Infrastructure.Erasure;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Erasure;

internal sealed class EraseStudentValidator : AbstractValidator<EraseStudentCommand>
{
    public EraseStudentValidator()
    {
        RuleFor(c => c.Parts).Must(p => p is ErasureParts.Rest or ErasureParts.Medical or ErasureParts.All);
        RuleFor(c => c.Reason).IsInEnum();
    }
}

/// <summary>Erases a student whose period has ended, or for whom somebody asked.</summary>
internal sealed class EraseStudentHandler(StudentsDbContext db, ErasingWrites erasing, ErasurePeriodReads periods, TimeProvider clock)
    : ICommandHandler<EraseStudentCommand, StudentErased>
{
    public async Task<Result<StudentErased>> HandleAsync(EraseStudentCommand command, CancellationToken ct = default)
    {
        await db.LockStudentRowAsync(command.StudentId, ct);
        if (await db.Students.AsNoTracking().Where(s => s.Id == command.StudentId).Select(s => (StudentStatus?)s.Status).SingleOrDefaultAsync(ct) is not { } status)
        {
            return StudentsErrors.StudentNotFound;
        }

        if (status.IsAtTheSchool())
        {
            return StudentsErrors.ErasureStudentActive;
        }

        // Here and not only in who sends the command, so that no way to erase goes past a hold.
        if (await db.ErasureHolds.AnyAsync(h => h.StudentId == command.StudentId && h.LiftedAt == null, ct))
        {
            return StudentsErrors.ErasureOnHold;
        }

        if (!command.Parts.HasFlag(ErasureParts.Rest) && !(await periods.WithoutRestAsync([command.StudentId], ct)).Contains(command.StudentId))
        {
            return StudentsErrors.ErasureRestFirst;
        }

        StudentErasureRecord record = new()
        {
            Id = Guid.CreateVersion7(),
            StudentId = command.StudentId,
            Rest = command.Parts.HasFlag(ErasureParts.Rest),
            Medical = command.Parts.HasFlag(ErasureParts.Medical),
            Reason = command.Reason.ToString(),
            ErasedAt = clock.GetUtcNow(),
            ErasedBy = command.By,
        };
        return new StudentErased(record.Id, record.ErasedAt, await erasing.EraseAsync(command.StudentId, [record], ct));
    }
}

/// <summary>Runs the erasers of all modules in the transaction of the command, and then clears what the modules share. The files go once that is committed.</summary>
internal sealed class ErasingWrites(
    StudentsDbContext db, IEnumerable<IStudentEraser> erasers, IParentAccounts parents, IUserDirectory users, ErasedFileWrites files,
    ErasureLedger ledger, ErasureLedgerWrites ledgerWrites, AfterCommit afterCommit, TimeProvider clock)
{
    /// <summary>Whoever calls it holds the row of the student, and knows that they may be erased.</summary>
    /// <param name="records">What is written down of it, the earliest first. They say which parts go.</param>
    public async Task<IReadOnlyList<DataRecipient>> EraseAsync(Guid studentId, IReadOnlyList<StudentErasureRecord> records, CancellationToken ct)
    {
        // The rest even when it went years ago: a photo or a Draft IEP can have come after it, and nothing may outlive the student.
        IReadOnlyList<FormerGuardian> former = await FormerGuardiansAsync(studentId, ct);
        StudentErasure erasure = new(
            studentId, records.Any(r => r.Medical), await GuardiansWhoGoAsync(studentId, former, ct), records[0].ErasedAt);
        foreach (FormerGuardian guardian in former.Where(g => g.HadAccess))
        {
            erasure.Received(RecipientKind.Guardian, guardian.UserId);
        }

        foreach (IStudentEraser eraser in erasers.OrderBy(e => e.Order))
        {
            await eraser.EraseAsync(erasure, ct);
        }

        IReadOnlyList<DataRecipient> recipients = await NamesAsync(erasure, ct);
        foreach (ErasedGuardian guardian in erasure.Guardians)
        {
            erasure.RemovedFiles([await parents.EraseAsync(guardian.UserId, erasure.At, ct)]);
        }

        db.Erasures.AddRange(records);
        string[] waiting = await db.FilesToDelete.Where(f => erasure.Files.Contains(f.StorageKey)).Select(f => f.StorageKey).ToArrayAsync(ct);
        db.FilesToDelete.AddRange(erasure.Files.Except(waiting).Select(key => new FileToDelete { StorageKey = key, AddedAt = clock.GetUtcNow() }));
        await db.SaveChangesAsync(ct);

        // Last: the erasers wrote entries with old values of their own.
        await db.ClearTracesAsync(erasure, ct);
        foreach (StudentErasureRecord record in records)
        {
            Guid entry = await ledgerWrites.AddAsync(record, ct);
            afterCommit.Add(() => ledger.Confirm(entry));
        }

        afterCommit.Add(() => files.DeleteWaitingAsync(CancellationToken.None));
        return recipients;
    }

    /// <summary>Those who were taken off the student before. Only the audit log still knows them.</summary>
    private async Task<IReadOnlyList<FormerGuardian>> FormerGuardiansAsync(Guid studentId, CancellationToken ct) =>
        await db.Database.SqlQuery<FormerGuardian>($"""
            SELECT (v.link ->> 'UserId')::uuid AS "UserId", bool_or(coalesce((v.link ->> 'HasAccess')::boolean, false)) AS "HadAccess"
            FROM shared.audit_logs a CROSS JOIN LATERAL (VALUES (a.old_values), (a.new_values)) v(link)
            WHERE a.entity_name = 'StudentGuardian' AND v.link ->> 'StudentId' = {studentId.ToString()} AND v.link ->> 'UserId' IS NOT NULL
            GROUP BY 1
            """).ToListAsync(ct);

    /// <summary>The guardians without another child here, whether that one left or not, but for <see cref="IParentAccounts.WhoKeepTheirAccountAsync"/>.</summary>
    private async Task<IReadOnlyList<ErasedGuardian>> GuardiansWhoGoAsync(Guid studentId, IReadOnlyList<FormerGuardian> former, CancellationToken ct)
    {
        Guid[] all = [.. await db.Guardians.Where(g => g.StudentId == studentId).Select(g => g.UserId).ToListAsync(ct), .. former.Select(g => g.UserId)];
        Guid[] others = await db.Guardians.Where(g => all.Contains(g.UserId) && g.StudentId != studentId).Select(g => g.UserId).ToArrayAsync(ct);
        Guid[] only = [.. all.Except(others)];
        IReadOnlySet<Guid> keep = await parents.WhoKeepTheirAccountAsync(only, ct);
        return [.. (await parents.GetManyAsync(only.Except(keep), ct)).Select(p => new ErasedGuardian(p.Id, p.Email, p.Phone))];
    }

    private async Task<IReadOnlyList<DataRecipient>> NamesAsync(StudentErasure erasure, CancellationToken ct)
    {
        var names = (await users.GetManyAsync(erasure.Recipients.Select(r => r.UserId).OfType<Guid>(), ct)).ToDictionary(u => u.Id);
        return [.. erasure.Recipients
            .Select(r => r.UserId is { } id ? (r.Kind, Name: names.GetValueOrDefault(id)?.FullName, NameEn: names.GetValueOrDefault(id)?.FullNameEn) : (r.Kind, r.Name, null))
            .Where(r => r.Name is not null)
            .OrderBy(r => r.Kind).ThenBy(r => r.Name, StringComparer.Ordinal)
            .Select(r => new DataRecipient(r.Kind, r.Name!, r.NameEn))];
    }

    private sealed record FormerGuardian(Guid UserId, bool HadAccess);
}
