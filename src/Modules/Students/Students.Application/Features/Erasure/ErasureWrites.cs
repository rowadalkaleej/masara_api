using BuildingBlocks;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts.Erasure;
using Students.Domain.Erasure;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Erasure;

/// <summary>What the two ways to erase a student share: the approval of a request, and the end of a period.</summary>
internal sealed class ErasureWrites(StudentsDbContext db, ICommandHandler<EraseStudentCommand, StudentErased> erase, ICurrentUser currentUser)
{
    /// <summary>Whoever erases or enrols the student, changes their status, places a hold or records a request holds this row to the end of the transaction.
    /// Everything that is decided on is read after it.</summary>
    public Task LockStudentAsync(Guid studentId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT 1 FROM students.students WHERE \"Id\" = {studentId} FOR UPDATE", ct);

    /// <summary>The command itself refuses a student who is Active or on hold.</summary>
    public async Task<Result<ErasedStudent>> EraseAsync(Student student, StudentKeeping keeping, ErasureParts parts, ErasureReason reason, CancellationToken ct)
    {
        Result<StudentErased> erased = await erase.HandleAsync(new EraseStudentCommand(student.Id, parts, reason, currentUser.UserId), ct);
        return erased.IsFailure
            ? erased.Error
            : new ErasedStudent(student.Id, NamesOf(parts), erased.Value!.ErasedAt, parts.HasFlag(ErasureParts.Medical) ? null : keeping.Until.Medical,
                BackupExpiresOn(keeping.Today), [.. erased.Value.Recipients.Select(r => new RecipientItem(r.Kind.ToString(), r.Name))]);
    }

    public static DateOnly BackupExpiresOn(DateOnly erasedOn) => erasedOn.AddDays(KeptUntil.BackupDays);

    public static IReadOnlyList<string> NamesOf(ErasureParts parts) =>
        [.. new[] { ErasureParts.Rest, ErasureParts.Medical }.Where(p => parts.HasFlag(p)).Select(p => p.ToString())];
}
