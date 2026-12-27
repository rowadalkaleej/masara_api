using System.Globalization;
using BuildingBlocks.Events;
using Diagnosis.Contracts;
using Diagnosis.Contracts.CareTeam;
using Identity.Contracts.Users;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>Tells staff about an IEP, in the app only, with a link to it, and the guardians by the rule for what they are newly shown. The
/// module sends it itself, as Conversations does, because Notifications comes before it in the order of the modules.</summary>
internal sealed class IepMessageWrites(
    IStudentDirectory students, IUserDirectory users, CareTeamReads careTeams, GroupTeacherReads groupTeachers, ISpecialEducationSupervision supervision,
    INotificationSender sender)
{
    public static string LinkTo(Guid iepId) => $"/iep/ieps/{iepId}";

    /// <summary>The view of the teachers of the student's group, who do not open the IEP.</summary>
    public static string ClassLinkTo(Guid studentId) => $"/iep/students/{studentId}/accommodations";

    /// <param name="except">Who acted; null when nobody did.</param>
    /// <param name="subjectId">What it is about, when that is one thing on the IEP and not the whole IEP.</param>
    /// <param name="more">What else the text names.</param>
    public async Task ToSupervisorsAsync(
        Guid studentId, Guid iepId, string key, Guid? except, CancellationToken ct, DateOnly? date = null, Guid? subjectId = null,
        IReadOnlyDictionary<string, string>? more = null)
    {
        if (await FindAsync(studentId, ct) is { } student)
        {
            await SendAsync(
                student, iepId, key, await users.GetSupervisorsOfBranchAsync(student.BranchId, ct), except, ct, date, subjectId: subjectId, more: more);
        }
    }

    /// <summary>The teachers of the student's group, with a link to their view. Not those who read the whole IEP as a care team member: they
    /// are told of every edit.</summary>
    /// <param name="except">Who acted.</param>
    public async Task ToGroupTeachersAsync(Guid studentId, Guid iepId, Guid except, CancellationToken ct)
    {
        if (await FindAsync(studentId, ct) is { } student)
        {
            IReadOnlySet<Guid> careTeam = await careTeams.WithAccessAsync(student, ct);
            await SendAsync(
                student, iepId, NotificationTemplateKeys.IepClassAccommodations,
                (await groupTeachers.OfAsync([student], ct))[student.Id].Where(t => !careTeam.Contains(t)), except, ct, link: ClassLinkTo(studentId));
        }
    }

    /// <summary>The members who read the IEP: those who work in the student's branch.</summary>
    /// <param name="except">Who acted.</param>
    public async Task ToCareTeamAsync(Guid studentId, Guid iepId, string key, Guid except, CancellationToken ct)
    {
        if (await FindAsync(studentId, ct) is { } student)
        {
            await SendAsync(student, iepId, key, await careTeams.WithAccessAsync(student, ct), except, ct);
        }
    }

    /// <summary>One person about one objective, while they work on the IEP: as a care team member with access, or as a Supervisor of the
    /// student.</summary>
    public async Task ToOneAsync(Guid userId, Guid studentId, Guid iepId, Guid objectiveId, string key, string reason, CancellationToken ct)
    {
        if (await FindAsync(studentId, ct) is { } student
            && (await supervision.CanActAsSupervisorAsync(userId, student.Id, ct) || (await careTeams.WithAccessAsync(student, ct)).Contains(userId)))
        {
            await SendAsync(student, iepId, key, [userId], null, ct, reason: reason, subjectId: objectiveId);
        }
    }

    /// <summary>The guardians who see the student among their children, with a link to the page of the child: at most one a day outside the
    /// app.</summary>
    /// <param name="except">Who acted. They may be one of them.</param>
    public async Task ToGuardiansAsync(Guid studentId, string key, Guid except, CancellationToken ct)
    {
        if (await FindAsync(studentId, ct) is { } student)
        {
            await sender.SendNewlyShownAsync(
                [.. (await students.GetGuardiansSeeingAsync(studentId, ct)).Where(g => g != except)], key, DataOf(student), student.Id, student.BranchId,
                $"/my-children/{studentId}", ct);
        }
    }

    private async Task<StudentSummary?> FindAsync(Guid studentId, CancellationToken ct) => (await students.GetAsync([studentId], ct)).SingleOrDefault();

    private Task SendAsync(
        StudentSummary student, Guid iepId, string key, IEnumerable<Guid> to, Guid? except, CancellationToken ct, DateOnly? date = null, string? reason = null,
        Guid? subjectId = null, IReadOnlyDictionary<string, string>? more = null, string? link = null) =>
        sender.SendInAppAsync(
            [.. to.Where(u => u != except).Distinct()], key,
            new Dictionary<string, string>(DataOf(student).Concat(more ?? new Dictionary<string, string>()))
            {
                ["date"] = date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
                ["reason"] = reason ?? string.Empty,
            },
            student.Id, link ?? LinkTo(iepId), subjectId: subjectId ?? iepId, ct);

    private static Dictionary<string, string> DataOf(StudentSummary student) => new()
    {
        ["studentAr"] = student.FullNameAr,
        ["studentEn"] = student.FullNameEn ?? student.FullNameAr,
        ["number"] = student.StudentNumber,
    };
}

/// <summary>Tells the Supervisors of the student's branch that there is a Draft to finish. Not the one who approved the diagnosis:
/// they know that a Draft comes of it. Nobody when it is no longer a Draft by now.</summary>
internal sealed class IepDraftCreatedNotification(IepWorkWrites work, IepMessageWrites messages) : IIntegrationEventHandler<IepDraftCreated>
{
    public async Task HandleAsync(IepDraftCreated e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        if (await work.IsDraftAsync(e.IepId, ct))
        {
            await messages.ToSupervisorsAsync(e.StudentId, e.IepId, NotificationTemplateKeys.IepDraftCreated, e.ApprovedBy, ct);
        }
    }
}

/// <summary>Tells the guardians that they can read the IEP. Not when it was hidden again or ended by now.</summary>
internal sealed class IepShownToGuardianNotification(IepDbContext db, IepMessageWrites messages) : IIntegrationEventHandler<IepShownToGuardian>
{
    public async Task HandleAsync(IepShownToGuardian e, CancellationToken ct)
    {
        if (await db.Ieps.AsNoTracking().SingleOrDefaultAsync(i => i.Id == e.IepId && i.Status == IepStatus.Active, ct) is { IsVisibleToGuardians: true })
        {
            await messages.ToGuardiansAsync(e.StudentId, NotificationTemplateKeys.IepToRead, e.By, ct);
        }
    }
}

internal sealed class IepEditedNotification(IepMessageWrites messages) : IIntegrationEventHandler<IepEdited>
{
    public Task HandleAsync(IepEdited e, CancellationToken ct) =>
        messages.ToCareTeamAsync(e.StudentId, e.IepId, NotificationTemplateKeys.IepEdited, e.By, ct);
}

/// <summary>Not when it is no longer a Draft by now.</summary>
internal sealed class IepActivationNearNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages) : IIntegrationEventHandler<IepActivationNear>
{
    public async Task HandleAsync(IepActivationNear e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        if (await db.Ieps.Where(i => i.Id == e.IepId && i.Status == IepStatus.Draft).Select(i => (DateOnly?)i.ActivateBy).SingleOrDefaultAsync(ct) is { } activateBy)
        {
            await messages.ToSupervisorsAsync(e.StudentId, e.IepId, NotificationTemplateKeys.IepActivationNear, null, ct, activateBy);
        }
    }
}

/// <summary>Not when it was decided or withdrawn by now, nor when it was sent again since: that has an event of its own.</summary>
internal sealed class PendingObjectiveSentNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages) : IIntegrationEventHandler<PendingObjectiveSent>
{
    public async Task HandleAsync(PendingObjectiveSent e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        if (await db.Objectives.AnyAsync(o => o.Id == e.ObjectiveId && o.OwnText == OwnTextState.Waiting && o.SentAt <= e.OccurredAtUtc, ct))
        {
            await work.MarkPendingObjectivesAsync(e.IepId, OwnTextState.Waiting, e.ObjectiveId, ct);
            await messages.ToSupervisorsAsync(e.StudentId, e.IepId, NotificationTemplateKeys.IepPendingObjectiveSent, e.By, ct, subjectId: e.ObjectiveId);
        }
    }
}

/// <summary>Tells the author, unless they rejected it themselves or no longer work on the IEP. Not when it was sent again or withdrawn by
/// now, also when it was rejected once more since.</summary>
internal sealed class PendingObjectiveRejectedNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages)
    : IIntegrationEventHandler<PendingObjectiveRejected>
{
    public async Task HandleAsync(PendingObjectiveRejected e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        var rejected = await db.Objectives.Where(o => o.Id == e.ObjectiveId && o.OwnText == OwnTextState.Rejected && o.DecidedAt <= e.OccurredAtUtc)
            .Select(o => new { AuthorId = o.AuthorId!.Value, Reason = o.RejectReason! }).SingleOrDefaultAsync(ct);
        if (rejected is null)
        {
            return;
        }

        await work.MarkPendingObjectivesAsync(e.IepId, OwnTextState.Rejected, e.ObjectiveId, ct);
        if (rejected.AuthorId != e.By)
        {
            await messages.ToOneAsync(
                rejected.AuthorId, e.StudentId, e.IepId, e.ObjectiveId, NotificationTemplateKeys.IepPendingObjectiveRejected, rejected.Reason, ct);
        }
    }
}

/// <summary>Asks the Supervisors to give the objectives of someone who left the care team to somebody else. The objectives keep the
/// name until then. Not when they are back on the care team by now.</summary>
internal sealed class ObjectivesLeftToReassignNotification(IepDbContext db, ICareTeamDirectory careTeams, IepWorkWrites work, IepMessageWrites messages)
    : IIntegrationEventHandler<CareTeamMemberLeft>
{
    public async Task HandleAsync(CareTeamMemberLeft e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        Guid[] ieps = await db.Ieps
            .Where(i => i.StudentId == e.StudentId && (i.Status == IepStatus.Draft || i.Status == IepStatus.Active)
                && i.Objectives.Any(o => o.ResponsibleId == e.UserId && o.Status == IepObjectiveStatus.NotStarted))
            .OrderBy(i => i.CreatedAt).Select(i => i.Id).ToArrayAsync(ct);
        if (ieps.Length == 0 || (await careTeams.GetMembersAsync([e.StudentId], ct)).Any(m => m.UserId == e.UserId))
        {
            return;
        }

        foreach (Guid iep in ieps)
        {
            await messages.ToSupervisorsAsync(e.StudentId, iep, NotificationTemplateKeys.IepObjectivesToReassign, e.By, ct);
        }
    }
}
