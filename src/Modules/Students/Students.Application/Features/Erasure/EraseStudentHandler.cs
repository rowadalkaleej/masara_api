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
        await db.Database.LockAsync("students.erasure", command.StudentId, ct);
        if (await db.Students.AsNoTracking().Where(s => s.Id == command.StudentId).Select(s => (StudentStatus?)s.Status).SingleOrDefaultAsync(ct) is not { } status)
        {
            return StudentsErrors.StudentNotFound;
        }

        if (status == StudentStatus.Active)
        {
            return StudentsErrors.ErasureStudentActive;
        }

        bool rest = command.Parts.HasFlag(ErasureParts.Rest);
        if (!rest && !await IsRestErasedAsync(command.StudentId, ct))
        {
            return StudentsErrors.ErasureRestFirst;
        }

        StudentErasure erasure = new(command.StudentId, rest, command.Parts.HasFlag(ErasureParts.Medical), await GuardiansWhoGoAsync(command.StudentId, ct));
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
            Rest = erasure.Rest,
            Medical = erasure.Medical,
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

    /// <summary>The guardians without another child here, whether that one left or not. An account of the staff stays.</summary>
    private async Task<IReadOnlyList<ErasedGuardian>> GuardiansWhoGoAsync(Guid studentId, CancellationToken ct)
    {
        Guid[] only = await db.Guardians.Where(g => g.StudentId == studentId && !db.Guardians.Any(o => o.UserId == g.UserId && o.StudentId != studentId))
            .Select(g => g.UserId).Distinct().ToArrayAsync(ct);
        return [.. (await parents.GetManyAsync(only, ct)).Where(p => !p.IsStaff).Select(p => new ErasedGuardian(p.Id, p.Email, p.Phone))];
    }

    private async Task<IReadOnlyList<DataRecipient>> NamesAsync(StudentErasure erasure, CancellationToken ct)
    {
        var names = (await users.GetManyAsync(erasure.Recipients.Select(r => r.UserId).OfType<Guid>(), ct)).ToDictionary(u => u.Id, u => u.FullName);
        return [.. erasure.Recipients
            .Select(r => (r.Kind, Name: r.UserId is { } user ? names.GetValueOrDefault(user) : r.Name))
            .Where(r => r.Name is not null).Distinct()
            .OrderBy(r => r.Kind).ThenBy(r => r.Name, StringComparer.Ordinal)
            .Select(r => new DataRecipient(r.Kind, r.Name!))];
    }
}
