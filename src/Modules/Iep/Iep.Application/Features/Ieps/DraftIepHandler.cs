using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Diagnosis.Contracts;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Application.Features.Ieps;

/// <summary>An Eligible diagnosis, a first one or a re-diagnosis, gives the student a Draft IEP, unless they have one: that one
/// stays as it is. When a re-diagnosis has another outcome while an IEP is Active, the Supervisors are told.</summary>
internal sealed class DraftIepHandler(IepDbContext db, DraftIepWrites drafts, StudentNewsWrites news, TimeProvider clock)
    : IIntegrationEventHandler<EducationalDiagnosisApproved>
{
    /// <summary>The decorator saves, in the transaction that holds the lock.</summary>
    public async Task HandleAsync(EducationalDiagnosisApproved e, CancellationToken ct)
    {
        await db.Database.LockAsync(IepLocks.Student, e.StudentId, ct);
        await news.ReDiagnosedAsync(e.StudentId, e.EducationalDiagnosisId, e.Outcome, ct);
        if (e.Outcome != DraftIepWrites.Eligible)
        {
            return;
        }

        if (await db.Ieps.AnyAsync(
            i => i.StudentId == e.StudentId && (i.Status == IepStatus.Draft || i.EducationalDiagnosisId == e.EducationalDiagnosisId), ct))
        {
            return;
        }

        await drafts.AddAsync(e.EducationalDiagnosisId, e.ApprovedBy, clock.GetUtcNow(), ct);
    }
}

internal static class IepLocks
{
    /// <summary>Every change of the IEPs of a student takes it, before it reads what it decides on.</summary>
    public const string Student = "iep.student_ieps";

    /// <summary>Everything that puts a session on a day of a branch, takes it off, orders it or gives it to somebody else takes the one of the branch, and always
    /// before that of a student. Nothing that has that of a student takes this one.</summary>
    public const string ClassSchedule = "iep.class_schedule";

    /// <summary>Whatever takes a session out of a group takes the one of the group, after those of the students and before it looks who is left
    /// (<see cref="SessionGroupWrites"/>). Nothing that has it takes that of a branch or of a student.</summary>
    public const string SessionGroup = "iep.session_group";

    /// <summary>A start takes the one of who holds the session and then that of its Room, after that of the student (<see cref="RunningSessionChecks"/>).
    /// Nothing that has one of these takes that of a branch or of a student.</summary>
    public const string RunningTeacher = "iep.running_teacher";
    public const string RunningRoom = "iep.running_room";
}
