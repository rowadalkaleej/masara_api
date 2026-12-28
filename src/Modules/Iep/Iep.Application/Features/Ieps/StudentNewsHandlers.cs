using BuildingBlocks.Events;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Students.Contracts;
using Students.Contracts.Enrolments;

namespace Iep.Application.Features.Ieps;

/// <summary>What happens to a student and concerns the Supervisors because of an open IEP. Nothing on the IEP changes by it: the access
/// follows the student by itself, and what becomes of the IEP is for the Supervisors to decide. Each message goes by what is true now, and
/// one that is told anew takes the place of the one before it.</summary>
internal sealed class StudentNewsWrites(
    IepDbContext db, IStudentDirectory students, SessionGroupWrites groups, IepWorkWrites work, IepMessageWrites messages)
{
    private static readonly Dictionary<string, (string Ar, string En)> Outcomes = new()
    {
        ["NotEligible"] = ("غير مؤهل", "Not eligible"),
        ["UnderObservation"] = ("تحت الملاحظة", "Under observation"),
    };

    private sealed record OpenIep(Guid Id, IepStatus Status, DateTimeOffset? ChangedAt);

    /// <summary>The Supervisors of the new branch are told of each open IEP: of an Active one that it needs new providers, and of a Draft
    /// as of a new one, because it is theirs to finish from now on. Not of an Active one when somebody worked on it since the move and
    /// no provider is missing.</summary>
    public async Task MovedAsync(Guid studentId, Guid fromBranchId, Guid toBranchId, DateTimeOffset at, CancellationToken ct)
    {
        await work.LockAsync(studentId, ct);
        (StudentSummary student, IReadOnlyList<OpenIep> ieps) = await ReadAsync(studentId, ct);
        foreach (OpenIep iep in ieps)
        {
            // The others of a group stay behind. In the new branch the session keeps its day and stands there by itself.
            await groups.LeaveAllAsync(db.Sessions.OfIep(db, iep.Id).Where(s => s.Status == SessionStatus.Planned), ct);
            await work.MarkForWhoLostAccessAsync(student, fromBranchId, iep.Id, ct);

            // One who had left is a student again with the move.
            await work.MarkLeftAsync(student, iep.Id, ct);
            if (student.BranchId != toBranchId)
            {
                // Moved on since: that has an event of its own.
                continue;
            }

            if (iep.Status == IepStatus.Draft)
            {
                await TellAnewAsync(studentId, iep.Id, NotificationTemplateKeys.IepDraftCreated, null, ct);
            }
            else if (!(iep.ChangedAt > at) || await work.NeedsProviderAsync(student, iep.Id, ct))
            {
                await TellAnewAsync(studentId, iep.Id, NotificationTemplateKeys.IepProvidersToSet, null, ct);
            }
        }
    }

    /// <summary>The status of the student changed. The Supervisors are told when the student is no longer at the school.</summary>
    public async Task StatusChangedAsync(Guid studentId, CancellationToken ct)
    {
        await work.LockAsync(studentId, ct);
        (StudentSummary student, IReadOnlyList<OpenIep> ieps) = await ReadAsync(studentId, ct);
        foreach (OpenIep iep in ieps)
        {
            if (student.IsApplicantOrEnrolled)
            {
                await work.MarkLeftAsync(student, iep.Id, ct);
            }
            else
            {
                await TellAnewAsync(studentId, iep.Id, NotificationTemplateKeys.IepStudentLeft, null, ct);
            }
        }
    }

    /// <summary>A diagnosis was approved. When an Active IEP came of an earlier one and this one is not Eligible, the Supervisors are told,
    /// who approved it included: approving decides nothing about the IEP. The caller holds the lock.</summary>
    public async Task ReDiagnosedAsync(Guid studentId, Guid diagnosisId, string outcome, CancellationToken ct)
    {
        Guid[] active = await db.Ieps.Where(i => i.StudentId == studentId && i.Status == IepStatus.Active && i.EducationalDiagnosisId != diagnosisId)
            .Select(i => i.Id).ToArrayAsync(ct);
        foreach (Guid iep in active)
        {
            if (outcome == DraftIepWrites.Eligible)
            {
                await work.MarkAsync(NotificationTemplateKeys.IepEligibilityChanged, iep, waits: false, ct);
            }
            else
            {
                (string ar, string en) = Outcomes[outcome];
                await TellAnewAsync(
                    studentId, iep, NotificationTemplateKeys.IepEligibilityChanged,
                    new Dictionary<string, string> { ["outcomeAr"] = ar, ["outcomeEn"] = en }, ct);
            }
        }
    }

    private async Task TellAnewAsync(Guid studentId, Guid iepId, string key, IReadOnlyDictionary<string, string>? more, CancellationToken ct)
    {
        await work.MarkAsync(key, iepId, waits: false, ct);
        await messages.ToSupervisorsAsync(studentId, iepId, key, null, ct, more: more);
    }

    /// <summary>After the lock.</summary>
    private async Task<(StudentSummary Student, IReadOnlyList<OpenIep> Ieps)> ReadAsync(Guid studentId, CancellationToken ct) =>
        ((await students.GetAsync([studentId], ct)).Single(),
            await db.Ieps.Where(i => i.StudentId == studentId && (i.Status == IepStatus.Draft || i.Status == IepStatus.Active))
                .OrderBy(i => i.CreatedAt).Select(i => new OpenIep(i.Id, i.Status, i.ChangedAt)).ToListAsync(ct));
}

/// <summary>Raised for a move to another group too, which changes nobody's access to the IEP.</summary>
internal sealed class StudentMovedHandler(StudentNewsWrites news) : IIntegrationEventHandler<StudentMoved>
{
    public Task HandleAsync(StudentMoved e, CancellationToken ct) =>
        e.FromBranchId is { } from ? news.MovedAsync(e.StudentId, from, e.ToBranchId, e.OccurredAtUtc, ct) : Task.CompletedTask;
}

/// <summary>When the status is set on the student's file.</summary>
internal sealed class StudentStatusHandler(StudentNewsWrites news) : IIntegrationEventHandler<StudentFileChanged>
{
    public Task HandleAsync(StudentFileChanged e, CancellationToken ct) =>
        e.What == StudentFileChanged.Status ? news.StatusChangedAsync(e.StudentId, ct) : Task.CompletedTask;
}

/// <summary>When the enrolment is withdrawn, which changes the status without the other event.</summary>
internal sealed class StudentWithdrawnHandler(StudentNewsWrites news) : IIntegrationEventHandler<StudentWithdrawn>
{
    public Task HandleAsync(StudentWithdrawn e, CancellationToken ct) => news.StatusChangedAsync(e.StudentId, ct);
}

/// <summary>When a student who left is enrolled again, which changes the status without the other event too. For every other student who is
/// enrolled nothing waits, and nobody is told.</summary>
internal sealed class StudentEnrolledHandler(StudentNewsWrites news) : IIntegrationEventHandler<StudentEnrolled>
{
    public Task HandleAsync(StudentEnrolled e, CancellationToken ct) => news.StatusChangedAsync(e.StudentId, ct);
}

/// <summary>Tells the teachers of the group that the accommodations changed. Not of a change on the Draft, which they do not see, and not
/// when the IEP ended by now.</summary>
internal sealed class ClassAccommodationsNotification(IepDbContext db, IepMessageWrites messages) : IIntegrationEventHandler<IepAccommodationsChanged>
{
    public async Task HandleAsync(IepAccommodationsChanged e, CancellationToken ct)
    {
        if (e.IsActive && await db.Ieps.AnyAsync(i => i.Id == e.IepId && i.Status == IepStatus.Active, ct))
        {
            await messages.ToGroupTeachersAsync(e.StudentId, e.IepId, e.By, ct);
        }
    }
}

/// <summary>The same when an IEP that has accommodations becomes Active: they are new to the teachers.</summary>
internal sealed class ClassAccommodationsStartNotification(IepDbContext db, IepMessageWrites messages) : IIntegrationEventHandler<IepActivated>
{
    public async Task HandleAsync(IepActivated e, CancellationToken ct)
    {
        if (await db.Ieps.AnyAsync(i => i.Id == e.IepId && i.Status == IepStatus.Active, ct)
            && await db.Accommodations.AnyAsync(a => a.IepId == e.IepId && a.AddedAt != null, ct))
        {
            await messages.ToGroupTeachersAsync(e.StudentId, e.IepId, e.By, ct);
        }
    }
}
