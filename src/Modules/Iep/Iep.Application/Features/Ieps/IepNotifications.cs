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

/// <summary>Tells staff about an IEP, in the app only, with a link to it. The module sends it itself, as Conversations does, because
/// Notifications comes before it in the order of the modules.</summary>
internal sealed class IepMessageWrites(
    IStudentDirectory students, IUserDirectory users, CareTeamReads careTeams, ISpecialEducationSupervision supervision, INotificationSender sender)
{
    /// <param name="except">Who acted; null when nobody did.</param>
    public async Task ToSupervisorsAsync(Guid studentId, Guid iepId, string key, Guid? except, CancellationToken ct, DateOnly? date = null)
    {
        if (await FindAsync(studentId, ct) is { } student)
        {
            await SendAsync(student, iepId, key, await users.GetSupervisorsOfBranchAsync(student.BranchId, ct), except, ct, date);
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

    /// <summary>One person, while they work on the IEP: as a care team member with access, or as a Supervisor of the student.</summary>
    public async Task ToOneAsync(Guid userId, Guid studentId, Guid iepId, string key, string reason, CancellationToken ct)
    {
        if (await FindAsync(studentId, ct) is { } student
            && (await supervision.CanActAsSupervisorAsync(userId, student.Id, ct) || (await careTeams.WithAccessAsync(student, ct)).Contains(userId)))
        {
            await SendAsync(student, iepId, key, [userId], null, ct, reason: reason);
        }
    }

    private async Task<StudentSummary?> FindAsync(Guid studentId, CancellationToken ct) => (await students.GetAsync([studentId], ct)).SingleOrDefault();

    private Task SendAsync(
        StudentSummary student, Guid iepId, string key, IEnumerable<Guid> to, Guid? except, CancellationToken ct, DateOnly? date = null, string? reason = null) =>
        sender.SendInAppAsync(
            [.. to.Where(u => u != except).Distinct()], key,
            new Dictionary<string, string>
            {
                ["studentAr"] = student.FullNameAr,
                ["studentEn"] = student.FullNameEn ?? student.FullNameAr,
                ["number"] = student.StudentNumber,
                ["date"] = date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
                ["reason"] = reason ?? string.Empty,
            },
            student.Id, $"/iep/ieps/{iepId}", subjectId: iepId, ct);
}

/// <summary>Tells the Supervisors of the student's branch that there is a Draft to finish. Not the one who approved the diagnosis:
/// they know that a Draft comes of it.</summary>
internal sealed class IepDraftCreatedNotification(IepMessageWrites messages) : IIntegrationEventHandler<IepDraftCreated>
{
    public Task HandleAsync(IepDraftCreated e, CancellationToken ct) =>
        messages.ToSupervisorsAsync(e.StudentId, e.IepId, NotificationTemplateKeys.IepDraftCreated, e.ApprovedBy, ct);
}

internal sealed class IepEditedNotification(IepMessageWrites messages) : IIntegrationEventHandler<IepEdited>
{
    public Task HandleAsync(IepEdited e, CancellationToken ct) =>
        messages.ToCareTeamAsync(e.StudentId, e.IepId, NotificationTemplateKeys.IepEdited, e.By, ct);
}

/// <summary>Not when it is no longer a Draft by now.</summary>
internal sealed class IepActivationNearNotification(IepDbContext db, IepMessageWrites messages) : IIntegrationEventHandler<IepActivationNear>
{
    public async Task HandleAsync(IepActivationNear e, CancellationToken ct)
    {
        if (await db.Ieps.Where(i => i.Id == e.IepId && i.Status == IepStatus.Draft).Select(i => (DateOnly?)i.ActivateBy).SingleOrDefaultAsync(ct) is { } activateBy)
        {
            await messages.ToSupervisorsAsync(e.StudentId, e.IepId, NotificationTemplateKeys.IepActivationNear, null, ct, activateBy);
        }
    }
}

/// <summary>Not when it was decided or withdrawn by now.</summary>
internal sealed class PendingObjectiveSentNotification(IepDbContext db, IepMessageWrites messages) : IIntegrationEventHandler<PendingObjectiveSent>
{
    public async Task HandleAsync(PendingObjectiveSent e, CancellationToken ct)
    {
        if (await db.Objectives.AnyAsync(o => o.Id == e.ObjectiveId && o.OwnText == OwnTextState.Waiting, ct))
        {
            await messages.ToSupervisorsAsync(e.StudentId, e.IepId, NotificationTemplateKeys.IepPendingObjectiveSent, e.By, ct);
        }
    }
}

/// <summary>Tells the author, unless they rejected it themselves or no longer work on the IEP. Not when it was sent again or withdrawn by
/// now.</summary>
internal sealed class PendingObjectiveRejectedNotification(IepDbContext db, IepMessageWrites messages) : IIntegrationEventHandler<PendingObjectiveRejected>
{
    public async Task HandleAsync(PendingObjectiveRejected e, CancellationToken ct)
    {
        var rejected = await db.Objectives.Where(o => o.Id == e.ObjectiveId && o.OwnText == OwnTextState.Rejected && o.AuthorId != e.By)
            .Select(o => new { AuthorId = o.AuthorId!.Value, Reason = o.RejectReason! }).SingleOrDefaultAsync(ct);
        if (rejected is not null)
        {
            await messages.ToOneAsync(rejected.AuthorId, e.StudentId, e.IepId, NotificationTemplateKeys.IepPendingObjectiveRejected, rejected.Reason, ct);
        }
    }
}

/// <summary>Asks the Supervisors to give the objectives of someone who left the care team to somebody else. The objectives keep the
/// name until then. Not when they are back on the care team by now.</summary>
internal sealed class ObjectivesLeftToReassignNotification(IepDbContext db, ICareTeamDirectory careTeams, IepMessageWrites messages)
    : IIntegrationEventHandler<CareTeamMemberLeft>
{
    public async Task HandleAsync(CareTeamMemberLeft e, CancellationToken ct)
    {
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
