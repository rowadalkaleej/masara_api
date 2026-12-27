using BuildingBlocks.Behaviors;
using BuildingBlocks.Erasure;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Identity.Contracts.Parents;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts.Erasure;
using Students.Domain;
using Students.Domain.Erasure;
using Students.Domain.Students;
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

/// <summary>Runs the erasers of all modules in one transaction, and then clears what the modules share. The files go once that is committed.</summary>
internal sealed class EraseStudentHandler(
    StudentsDbContext db, IEnumerable<IStudentEraser> erasers, IParentAccounts parents, IUserDirectory users, ErasedFileWrites files, AfterCommit afterCommit, TimeProvider clock)
    : ICommandHandler<EraseStudentCommand, StudentErased>
{
    public async Task<Result<StudentErased>> HandleAsync(EraseStudentCommand command, CancellationToken ct = default)
    {
        // Whoever enrols the student or changes their status writes this row, so it is over before the check or waits until the end.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM students.students WHERE \"Id\" = {command.StudentId} FOR UPDATE", ct);
        if (await db.Students.AsNoTracking().Where(s => s.Id == command.StudentId).Select(s => (StudentStatus?)s.Status).SingleOrDefaultAsync(ct) is not { } status)
        {
            return StudentsErrors.StudentNotFound;
        }

        if (status == StudentStatus.Active)
        {
            return StudentsErrors.ErasureStudentActive;
        }

        if (!command.Parts.HasFlag(ErasureParts.Rest) && !await IsRestErasedAsync(command.StudentId, ct))
        {
            return StudentsErrors.ErasureRestFirst;
        }

        // The rest even when it went years ago: a photo or a Draft IEP can have come after it, and nothing may outlive the student.
        IReadOnlyList<FormerGuardian> former = await FormerGuardiansAsync(command.StudentId, ct);
        StudentErasure erasure = new(
            command.StudentId, command.Parts.HasFlag(ErasureParts.Medical), await GuardiansWhoGoAsync(command.StudentId, former, ct));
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
            erasure.RemovedFiles([await parents.EraseAsync(guardian.UserId, ct)]);
        }

        DateTimeOffset now = clock.GetUtcNow();
        StudentErasureRecord record = new()
        {
            Id = Guid.CreateVersion7(),
            StudentId = command.StudentId,
            Rest = command.Parts.HasFlag(ErasureParts.Rest),
            Medical = command.Parts.HasFlag(ErasureParts.Medical),
            Reason = command.Reason.ToString(),
            ErasedAt = now,
            ErasedBy = command.By,
        };
        db.Erasures.Add(record);
        string[] waiting = await db.FilesToDelete.Where(f => erasure.Files.Contains(f.StorageKey)).Select(f => f.StorageKey).ToArrayAsync(ct);
        db.FilesToDelete.AddRange(erasure.Files.Except(waiting).Select(key => new FileToDelete { StorageKey = key, AddedAt = now }));
        await db.SaveChangesAsync(ct);

        // Last: the erasers wrote entries with old values of their own.
        await db.ClearTracesAsync(erasure, ct);
        afterCommit.Add(() => files.DeleteWaitingAsync(CancellationToken.None));
        return new StudentErased(record.Id, now, recipients);
    }

    /// <summary>A student who came back after the erasure has a new file, which goes first.</summary>
    private async Task<bool> IsRestErasedAsync(Guid studentId, CancellationToken ct) =>
        await db.Erasures.AnyAsync(e => e.StudentId == studentId && e.Rest, ct)
        && !await db.Guardians.AnyAsync(g => g.StudentId == studentId, ct)
        && !await db.Enrolments.AnyAsync(e => e.StudentId == studentId, ct);

    /// <summary>Those who were taken off the student before. Only the audit log still knows them.</summary>
    private async Task<IReadOnlyList<FormerGuardian>> FormerGuardiansAsync(Guid studentId, CancellationToken ct) =>
        await db.Database.SqlQuery<FormerGuardian>($"""
            SELECT (v.link ->> 'UserId')::uuid AS "UserId", bool_or(coalesce((v.link ->> 'HasAccess')::boolean, false)) AS "HadAccess"
            FROM shared.audit_logs a CROSS JOIN LATERAL (VALUES (a.old_values), (a.new_values)) v(link)
            WHERE a.entity_name = 'StudentGuardian' AND v.link ->> 'StudentId' = {studentId.ToString()} AND v.link ->> 'UserId' IS NOT NULL
            GROUP BY 1
            """).ToListAsync(ct);

    /// <summary>The guardians without another child here, whether that one left or not. An account of the staff stays.</summary>
    private async Task<IReadOnlyList<ErasedGuardian>> GuardiansWhoGoAsync(Guid studentId, IReadOnlyList<FormerGuardian> former, CancellationToken ct)
    {
        Guid[] all = [.. await db.Guardians.Where(g => g.StudentId == studentId).Select(g => g.UserId).ToListAsync(ct), .. former.Select(g => g.UserId)];
        Guid[] others = await db.Guardians.Where(g => all.Contains(g.UserId) && g.StudentId != studentId).Select(g => g.UserId).ToArrayAsync(ct);
        Guid[] only = [.. all.Except(others)];
        return [.. (await parents.GetManyAsync(only, ct)).Where(p => !p.IsStaff).Select(p => new ErasedGuardian(p.Id, p.Email, p.Phone))];
    }

    private async Task<IReadOnlyList<DataRecipient>> NamesAsync(StudentErasure erasure, CancellationToken ct)
    {
        var names = (await users.GetManyAsync(erasure.Recipients.Select(r => r.UserId).OfType<Guid>(), ct)).ToDictionary(u => u.Id, u => u.FullName);
        return [.. erasure.Recipients
            .Select(r => (r.Kind, Name: r.UserId is { } user ? names.GetValueOrDefault(user) : r.Name))
            .Where(r => r.Name is not null)
            .OrderBy(r => r.Kind).ThenBy(r => r.Name, StringComparer.Ordinal)
            .Select(r => new DataRecipient(r.Kind, r.Name!))];
    }

    private sealed record FormerGuardian(Guid UserId, bool HadAccess);
}
