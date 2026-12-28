using BuildingBlocks.Erasure;
using Microsoft.EntityFrameworkCore;
using Students.Application.Features.Students;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Erasure;

/// <summary>The student file. First, because its anonymous copy asks the Diagnosis module what the student had.</summary>
internal sealed class StudentsEraser(StudentsDbContext db, AnonymousCopyWrites copy, ErasurePeriodReads periods) : IStudentEraser
{
    public int Order => -10;

    public async Task EraseAsync(StudentErasure erasure, CancellationToken ct)
    {
        Guid id = erasure.StudentId;
        await copy.AddAsync(erasure, ct);
        await EraseRestAsync(erasure, await db.Students.SingleAsync(s => s.Id == id, ct), ct);
        if (erasure.Medical)
        {
            await db.Students.Where(s => s.Id == id).ExecuteDeleteAsync(ct);
        }
    }

    private async Task EraseRestAsync(StudentErasure erasure, Student student, CancellationToken ct)
    {
        Guid id = student.Id;
        foreach (Guid user in await db.Guardians.Where(g => g.StudentId == id && g.HasAccess).Select(g => g.UserId).ToListAsync(ct))
        {
            erasure.Received(RecipientKind.Guardian, user);
        }

        erasure.Removed(await db.Enrolments.Where(e => e.StudentId == id).Select(e => e.Id).ToListAsync(ct));
        erasure.RemovedFiles([student.PhotoKey]);
        if (student is { Status: StudentStatus.Applicant, HasAttended: false })
        {
            // Before the rows go that say it. Where that is not sure it was not later than the erasure.
            await db.KeepFileChangeAsync(id, (await periods.LastChangesAsync([student], ct)).TryGetValue(id, out DateTimeOffset at) ? at : erasure.At, ct);
        }

        await db.Scores.Where(s => s.StudentId == id).ExecuteDeleteAsync(ct);
        await db.TermLevels.Where(l => l.StudentId == id).ExecuteDeleteAsync(ct);
        await db.YearResults.Where(r => r.StudentId == id).ExecuteDeleteAsync(ct);
        await db.Enrolments.Where(e => e.StudentId == id).ExecuteDeleteAsync(ct);
        await db.PreviousSchools.Where(p => p.StudentId == id).ExecuteDeleteAsync(ct);
        await db.Suspensions.Where(s => s.StudentId == id).ExecuteDeleteAsync(ct);
        await db.Guardians.Where(g => g.StudentId == id).ExecuteDeleteAsync(ct);
        await db.Relatives.Where(r => r.StudentId == id || r.RelativeStudentId == id).ExecuteDeleteAsync(ct);

        Guid? family = student.FamilyId;
        student.EraseRest();
        await db.SaveChangesAsync(ct);
        if (family is { } familyId && !await db.Students.AnyAsync(s => s.FamilyId == familyId, ct))
        {
            erasure.Removed([familyId]);
            await db.Families.Where(f => f.Id == familyId).ExecuteDeleteAsync(ct);
        }

        Guid[] gone = [.. erasure.Guardians.Select(g => g.UserId)];
        await db.Families.Where(f => f.HeadUserId != null && gone.Contains(f.HeadUserId.Value))
            .ExecuteUpdateAsync(f => f.SetProperty(x => x.HeadUserId, (Guid?)null), ct);
    }
}
