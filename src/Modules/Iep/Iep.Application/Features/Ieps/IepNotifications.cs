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
    IStudentDirectory students, IUserDirectory users, ICareTeamDirectory careTeams, INotificationSender sender)
{
    /// <summary>Where the message leads.</summary>
    public static string LinkTo(Guid iepId) => $"/iep/ieps/{iepId}";

    /// <param name="except">Who acted; null when nobody did.</param>
    /// <param name="subjectId">What it is about, when that is one thing on the IEP and not the IEP.</param>
    public async Task ToSupervisorsAsync(
        Guid studentId, Guid iepId, string key, Guid? except, CancellationToken ct, DateOnly? date = null, Guid? subjectId = null)
    {
        if (await FindAsync(studentId, ct) is { } student)
        {
            await SendAsync(student, iepId, key, await users.GetSupervisorsOfBranchAsync(student.BranchId, ct), except, date, ct, subjectId);
        }
    }

    /// <summary>The members who read the IEP: those who work in the student's branch.</summary>
    /// <param name="except">Who acted.</param>
    public async Task ToCareTeamAsync(Guid studentId, Guid iepId, string key, Guid except, CancellationToken ct)
    {
        if (await FindAsync(studentId, ct) is { } student)
        {
            Guid[] members = [.. (await careTeams.GetMembersAsync([student.Id], ct)).Select(m => m.UserId)];
            await SendAsync(
                student, iepId, key, (await users.GetTeachersAndSpecialistsAsync([student.BranchId], members, ct)).Select(w => w.UserId), except, null, ct);
        }
    }

    private async Task<StudentSummary?> FindAsync(Guid studentId, CancellationToken ct) => (await students.GetAsync([studentId], ct)).SingleOrDefault();

    private Task SendAsync(StudentSummary student, Guid iepId, string key, IEnumerable<Guid> to, Guid? except, DateOnly? date, CancellationToken ct, Guid? subjectId = null) =>
        sender.SendInAppAsync(
            [.. to.Where(u => u != except).Distinct()], key,
            new Dictionary<string, string>
            {
                ["studentAr"] = student.FullNameAr,
                ["studentEn"] = student.FullNameEn ?? student.FullNameAr,
                ["number"] = student.StudentNumber,
                ["date"] = date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
            },
            student.Id, LinkTo(iepId), subjectId ?? iepId, ct);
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

/// <summary>Asks the Supervisors to give the objectives of someone who left the care team to somebody else. The objectives keep the
/// name until then. Not when they are back on the care team by now.</summary>
internal sealed class ObjectivesLeftToReassignNotification(IepDbContext db, ICareTeamDirectory careTeams, IepMessageWrites messages)
    : IIntegrationEventHandler<CareTeamMemberLeft>
{
    public async Task HandleAsync(CareTeamMemberLeft e, CancellationToken ct)
    {
        Guid[] ieps = await db.Ieps
            .Where(i => i.StudentId == e.StudentId && (i.Status == IepStatus.Draft || i.Status == IepStatus.Active) && i.Objectives.Any(o => o.ResponsibleId == e.UserId))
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
