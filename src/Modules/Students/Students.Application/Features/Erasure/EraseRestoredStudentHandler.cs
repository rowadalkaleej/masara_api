using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Application.Features.Students;
using Students.Domain;
using Students.Domain.Erasure;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Erasure;

/// <summary>Erases a student once more whom a restored backup brought back. It asks for no hold and no status: what the backup says of these is older than the erasure.
/// So it is not in the contracts, and only the erasure ledger leads here.</summary>
internal sealed record EraseRestoredStudentCommand(RestoredStudent Student) : ICommand;

internal sealed class EraseRestoredStudentHandler(StudentsDbContext db, ErasingWrites erasing) : ICommandHandler<EraseRestoredStudentCommand>
{
    public async Task<Result> HandleAsync(EraseRestoredStudentCommand command, CancellationToken ct = default)
    {
        Guid id = command.Student.StudentId;
        await db.LockStudentRowAsync(id, ct);
        if (await db.Students.SingleOrDefaultAsync(s => s.Id == id, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        // By the days of the ledger, so that nothing counts from the day of the restore.
        StudentErasureRecord[] records = [.. command.Student.Erasures.OrderBy(e => e.ErasedOn).Select(e => new StudentErasureRecord
        {
            Id = Guid.CreateVersion7(),
            StudentId = id,
            Rest = e.Rest,
            Medical = e.Medical,
            Reason = StudentErasureRecord.BackupRestored,
            ErasedAt = NoonOf(e.ErasedOn),
        })];
        if (student.Status == StudentStatus.Active)
        {
            // They left before they were erased. The day of that is lost, and without one the medical records would never be due.
            student.SetStatus(StudentStatus.Withdrawn, records[0].ErasedAt);
        }

        await erasing.EraseAsync(id, records, ct);
        return Result.Success();
    }

    /// <summary>In UTC, and so the same day in nearly every time zone.</summary>
    private static DateTimeOffset NoonOf(DateOnly day) => new(day, new TimeOnly(12, 0), TimeSpan.Zero);
}
