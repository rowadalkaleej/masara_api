using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Diagnosis.Contracts;
using Diagnosis.Contracts.CareTeam;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>What people were asked to do on an IEP, until somebody did it: then the notification is handled for everyone who was told. What
/// still waits is read from the IEP as it is now, so it does not matter in which order the events come, or how often.</summary>
internal sealed class IepWorkWrites(IepDbContext db, ICareTeamDirectory careTeams, INotificationMarks marks)
{
    /// <summary>Taken by whoever tells and whoever marks, before they read what waits. Without it, work that is done while the message goes
    /// out would be marked before the notification exists.</summary>
    public Task LockAsync(Guid studentId, CancellationToken ct) => db.Database.LockAsync(IepLocks.Student, studentId, ct);

    /// <summary>After an edit of the IEP.</summary>
    public async Task MarkDoneAsync(Guid studentId, Guid iepId, CancellationToken ct)
    {
        await MarkPendingObjectivesAsync(iepId, OwnTextState.Waiting, null, ct);
        await MarkPendingObjectivesAsync(iepId, OwnTextState.Rejected, null, ct);
        await MarkReassignedAsync(studentId, iepId, ct);
        await MarkSuggestionsAsync(iepId, ct);
        await MarkDraftAsync(iepId, ct);
        await MarkNoticeAsync(iepId, toldAnew: false, ct);
    }

    /// <summary>That an IEP is near its end waits until it ended, or got another end date.</summary>
    /// <param name="toldAnew">It is told of its end date now, so what was told before is handled.</param>
    public async Task MarkNoticeAsync(Guid iepId, bool toldAnew, CancellationToken ct)
    {
        bool waits = !toldAnew && await db.Ieps.AnyAsync(
            i => i.Id == iepId && i.Status == IepStatus.Active && db.EndNotices.Any(n => n.IepId == i.Id && n.EndDate == i.EndDate), ct);
        await marks.MarkHandledExceptAsync(NotificationTemplateKeys.IepNoticeStarted, IepMessageWrites.LinkTo(iepId), waits ? [iepId] : [], ct);
    }

    /// <summary>A Draft waits to be finished and activated.</summary>
    public Task<bool> IsDraftAsync(Guid iepId, CancellationToken ct) => db.Ieps.AnyAsync(i => i.Id == iepId && i.Status == IepStatus.Draft, ct);

    private async Task MarkDraftAsync(Guid iepId, CancellationToken ct)
    {
        Guid[] waiting = await IsDraftAsync(iepId, ct) ? [iepId] : [];
        foreach (string key in new[] { NotificationTemplateKeys.IepDraftCreated, NotificationTemplateKeys.IepActivationNear })
        {
            await marks.MarkHandledExceptAsync(key, IepMessageWrites.LinkTo(iepId), waiting, ct);
        }
    }

    /// <summary>What was suggested, of whatever kind, waits until a Supervisor decides on it, while the IEP is open.</summary>
    public Task<Guid[]> WaitingSuggestionsAsync(Guid iepId, CancellationToken ct) =>
        db.Suggestions.Where(s => s.IepId == iepId && s.Status == SuggestionStatus.Waiting
            && db.Ieps.Any(i => i.Id == iepId && (i.Status == IepStatus.Draft || i.Status == IepStatus.Active))).Select(s => s.Id).ToArrayAsync(ct);

    public async Task MarkSuggestionsAsync(Guid iepId, CancellationToken ct)
    {
        Guid[] waiting = await WaitingSuggestionsAsync(iepId, ct);
        await marks.MarkHandledExceptAsync(NotificationTemplateKeys.IepSuggestionWaiting, IepMessageWrites.LinkTo(iepId), waiting, ct);
    }

    /// <summary>What was told when Pending objectives came into this state is handled for those that are no longer in it.</summary>
    /// <param name="again">One that came into it again: what was told before is handled too, because it is told anew.</param>
    public async Task MarkPendingObjectivesAsync(Guid iepId, OwnTextState state, Guid? again, CancellationToken ct)
    {
        Guid[] waiting = await db.Ieps.Where(i => i.Id == iepId && (i.Status == IepStatus.Draft || i.Status == IepStatus.Active))
            .SelectMany(i => i.Objectives).Where(o => o.OwnText == state && o.Id != again).Select(o => o.Id).ToArrayAsync(ct);
        string key = state == OwnTextState.Waiting ? NotificationTemplateKeys.IepPendingObjectiveSent : NotificationTemplateKeys.IepPendingObjectiveRejected;
        await marks.MarkHandledExceptAsync(key, IepMessageWrites.LinkTo(iepId), waiting, ct);
    }

    /// <summary>It waits while someone who is not on the care team is responsible for an objective that is worked on.</summary>
    public async Task MarkReassignedAsync(Guid studentId, Guid iepId, CancellationToken ct)
    {
        Guid[] responsible = await db.Ieps.Where(i => i.Id == iepId && (i.Status == IepStatus.Draft || i.Status == IepStatus.Active))
            .SelectMany(i => i.Objectives).Where(o => o.Status == IepObjectiveStatus.NotStarted && o.ResponsibleId != null)
            .Select(o => o.ResponsibleId!.Value).Distinct().ToArrayAsync(ct);
        bool waits = responsible.Except((await careTeams.GetMembersAsync([studentId], ct)).Select(m => m.UserId)).Any();
        await marks.MarkHandledExceptAsync(NotificationTemplateKeys.IepObjectivesToReassign, IepMessageWrites.LinkTo(iepId), waits ? [iepId] : [], ct);
    }
}

internal sealed class IepWorkDoneHandler(IepWorkWrites work) : IIntegrationEventHandler<IepEdited>
{
    public async Task HandleAsync(IepEdited e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        await work.MarkDoneAsync(e.StudentId, e.IepId, ct);
    }
}

/// <summary>Diagnosis raises it too when someone is back on the care team, by being added or by being given a section.</summary>
internal sealed class BackOnCareTeamHandler(IepDbContext db, IepWorkWrites work) : IIntegrationEventHandler<SupervisorWorkChanged>
{
    public async Task HandleAsync(SupervisorWorkChanged e, CancellationToken ct)
    {
        Guid[] ieps = await db.Ieps.Where(i => i.StudentId == e.StudentId && (i.Status == IepStatus.Draft || i.Status == IepStatus.Active))
            .Select(i => i.Id).ToArrayAsync(ct);
        if (ieps.Length == 0)
        {
            return;
        }

        await work.LockAsync(e.StudentId, ct);
        foreach (Guid iep in ieps)
        {
            await work.MarkReassignedAsync(e.StudentId, iep, ct);
        }
    }
}
