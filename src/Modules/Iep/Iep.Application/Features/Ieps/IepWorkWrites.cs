using System.Linq.Expressions;
using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Diagnosis.Contracts;
using Diagnosis.Contracts.CareTeam;
using Identity.Contracts.Users;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>What people were asked to do on an IEP, until somebody did it: then the notification is handled for everyone who was told. What
/// still waits is read from the IEP as it is now, so it does not matter in which order the events come, or how often.</summary>
internal sealed class IepWorkWrites(
    IepDbContext db, IStudentDirectory students, IUserDirectory users, ISpecialEducationSupervision supervision, ICareTeamDirectory careTeams,
    CareTeamReads careTeamReads, WaitingChangeReads waitingChanges, BranchDateReads dates, INotificationMarks marks, TimeProvider clock)
{
    /// <summary>Every message that asks somebody to do something and leads to the IEP. That a change of a session waits and that one was left
    /// left open too long lead to the session.</summary>
    private static readonly string[] AsksForWork =
    [
        NotificationTemplateKeys.IepDraftCreated, NotificationTemplateKeys.IepActivationNear, NotificationTemplateKeys.IepPendingObjectiveSent,
        NotificationTemplateKeys.IepPendingObjectiveRejected, NotificationTemplateKeys.IepObjectivesToReassign, NotificationTemplateKeys.IepSuggestionWaiting,
        NotificationTemplateKeys.IepProvidersToSet, NotificationTemplateKeys.IepSessionsToReassign, NotificationTemplateKeys.IepStudentLeft, NotificationTemplateKeys.IepEligibilityChanged,
        NotificationTemplateKeys.IepNoticeStarted, NotificationTemplateKeys.IepReviewReminder, NotificationTemplateKeys.IepRuleMet,
        NotificationTemplateKeys.IepRuleNoLongerMet, NotificationTemplateKeys.IepCheckNotReached, NotificationTemplateKeys.IepNoImprovement,
        NotificationTemplateKeys.IepNoSession,
    ];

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
        await MarkRuleMetAsync(iepId, null, ct);
        await MarkRuleNoLongerMetAsync(iepId, null, ct);
        await MarkCheckNotReachedAsync(iepId, null, ct);
        await MarkReviewFlagsAsync(iepId, null, ct);
        await MarkDraftAsync(iepId, ct);
        await MarkNoticeAsync(iepId, toldAnew: false, ct);
        StudentSummary student = (await students.GetAsync([studentId], ct)).Single();
        await MarkProvidersAsync(student, iepId, ct);
        await MarkLeftAsync(student, iepId, ct);
        await MarkAsync(NotificationTemplateKeys.IepReviewReminder, iepId, await WantsReviewAsync(student, iepId, ct), ct);
        await MarkAsync(
            NotificationTemplateKeys.IepEligibilityChanged, iepId, await db.Ieps.AnyAsync(i => i.Id == iepId && i.Status == IepStatus.Active, ct), ct);
    }

    /// <summary>That an IEP is near its end waits until it ended, or got another end date.</summary>
    /// <param name="toldAnew">It is told of its end date now, so what was told before is handled.</param>
    public async Task MarkNoticeAsync(Guid iepId, bool toldAnew, CancellationToken ct)
    {
        bool waits = !toldAnew && await db.Ieps.AnyAsync(
            i => i.Id == iepId && i.Status == IepStatus.Active && db.EndNotices.Any(n => n.IepId == i.Id && n.EndDate == i.EndDate), ct);
        await MarkAsync(NotificationTemplateKeys.IepNoticeStarted, iepId, waits, ct);
    }

    /// <summary>What was told with this key about the IEP as a whole is handled, unless it still waits.</summary>
    public Task MarkAsync(string key, Guid iepId, bool waits, CancellationToken ct) =>
        marks.MarkHandledExceptAsync(key, IepMessageWrites.LinkTo(iepId), waits ? [iepId] : [], ct);

    /// <summary>Whether a session service of the Active IEP that still runs has a provider without access, as after a move of the
    /// student.</summary>
    public async Task<bool> NeedsProviderAsync(StudentSummary student, Guid iepId, CancellationToken ct)
    {
        List<SessionService> all = await db.SessionServices.AsNoTracking()
            .Where(s => s.IepId == iepId && db.Ieps.Any(i => i.Id == iepId && i.Status == IepStatus.Active)).ToListAsync(ct);
        if (all.Count == 0)
        {
            return false;
        }

        DateOnly today = await dates.TodayAsync(student, ct);
        IReadOnlySet<Guid> withAccess = await careTeamReads.WithAccessAsync(student, ct);
        return all.Exists(s => !s.HasEnded(today) && !withAccess.Contains(s.ProviderId));
    }

    /// <summary>Whether the Active IEP has no review that was recorded since the last term was near its end. Only for the reminder: nothing on the
    /// IEP says it.</summary>
    public async Task<bool> WantsReviewAsync(StudentSummary student, Guid iepId, CancellationToken ct)
    {
        ReviewReminder? last = await db.ReviewReminders.AsNoTracking()
            .Where(r => r.IepId == iepId && db.Ieps.Any(i => i.Id == iepId && i.Status == IepStatus.Active))
            .OrderByDescending(r => r.RemindedAt).ThenByDescending(r => r.TermEnd).FirstOrDefaultAsync(ct);
        if (last is null)
        {
            return false;
        }

        List<DateTimeOffset> recorded = await db.Reviews.Where(r => r.IepId == iepId).Select(r => r.RecordedAt).ToListAsync(ct);
        TimeZoneInfo zone = await dates.ZoneAsync(student.BranchId, ct);
        return !recorded.Exists(at => BranchDateReads.DateIn(zone, at) >= ReviewReminder.FirstDay(last.TermEnd));
    }

    /// <summary>Both that the student moved and that a provider left the care team wait for a new provider.</summary>
    public async Task MarkProvidersAsync(StudentSummary student, Guid iepId, CancellationToken ct)
    {
        bool waits = await NeedsProviderAsync(student, iepId, ct);
        await MarkAsync(NotificationTemplateKeys.IepProvidersToSet, iepId, waits, ct);
        await MarkAsync(NotificationTemplateKeys.IepSessionsToReassign, iepId, waits, ct);
    }

    /// <summary>It waits while the student is away and nobody ended the IEP.</summary>
    public async Task MarkLeftAsync(StudentSummary student, Guid iepId, CancellationToken ct) =>
        await MarkAsync(
            NotificationTemplateKeys.IepStudentLeft, iepId,
            !student.IsApplicantOrEnrolled
                && await db.Ieps.AnyAsync(i => i.Id == iepId && (i.Status == IepStatus.Draft || i.Status == IepStatus.Active), ct), ct);

    /// <summary>The student moved from this branch: nothing on the IEP waits any more for the Supervisors and the care team members who lost
    /// their access with it. The link leads them nowhere.</summary>
    public async Task MarkForWhoLostAccessAsync(StudentSummary student, Guid fromBranchId, Guid iepId, CancellationToken ct)
    {
        IReadOnlySet<Guid> withAccess = await careTeamReads.WithAccessAsync(student, ct);
        List<Guid> lost = [];
        foreach (Guid user in (await users.GetSupervisorsOfBranchAsync(fromBranchId, ct))
            .Union((await careTeams.GetMembersAsync([student.Id], ct)).Select(m => m.UserId)).Except(withAccess))
        {
            if (!await supervision.CanActAsSupervisorAsync(user, student.Id, ct))
            {
                lost.Add(user);
            }
        }

        Guid[] subjects =
        [
            iepId, .. await db.Objectives.Where(o => o.IepId == iepId).Select(o => o.Id).ToArrayAsync(ct),
            .. await db.Suggestions.Where(s => s.IepId == iepId).Select(s => s.Id).ToArrayAsync(ct),
            .. await ReviewFlagsToAnswer(iepId).Select(f => f.Id).ToArrayAsync(ct),
        ];
        DateTimeOffset now = clock.GetUtcNow();
        await marks.MarkHandledAsync(lost, AsksForWork, IepMessageWrites.LinkTo(iepId), subjects, now, ct);

        // Each has a link of its own. One that was decided is marked for everybody by its decision.
        foreach (WaitingChange change in await waitingChanges.OfAsync(iepId, ct))
        {
            await marks.MarkHandledAsync(
                lost, [change.IsOfFile ? NotificationTemplateKeys.IepFileRemovalProposed : NotificationTemplateKeys.IepSessionChangeProposed],
                IepMessageWrites.SessionLinkTo(change.SessionId), [change.Id], now, ct);
        }

        foreach (Guid session in await ToldLeftOpen().OfIep(db, iepId).Select(s => s.Id).ToListAsync(ct))
        {
            await marks.MarkHandledAsync(lost, [NotificationTemplateKeys.IepSessionLeftOpen], IepMessageWrites.SessionLinkTo(session), [session], now, ct);
        }
    }

    /// <summary>A Draft waits to be finished and activated.</summary>
    public Task<bool> IsDraftAsync(Guid iepId, CancellationToken ct) => db.Ieps.AnyAsync(i => i.Id == iepId && i.Status == IepStatus.Draft, ct);

    private async Task MarkDraftAsync(Guid iepId, CancellationToken ct)
    {
        bool waits = await IsDraftAsync(iepId, ct);
        await MarkAsync(NotificationTemplateKeys.IepDraftCreated, iepId, waits, ct);
        await MarkAsync(NotificationTemplateKeys.IepActivationNear, iepId, waits, ct);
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

    /// <summary>A proposed change of a session waits until it is accepted or rejected, by a Supervisor or by the end of the IEP. Each of these raises
    /// <see cref="SessionChangeDecided"/>, so no edit of the IEP has to look.</summary>
    public async Task MarkSessionChangeAsync(Guid sessionId, CancellationToken ct)
    {
        Guid[] waiting = await db.SessionChanges.Where(c => c.SessionId == sessionId && c.Status == SessionChangeStatus.Waiting).Select(c => c.Id).ToArrayAsync(ct);
        await marks.MarkHandledExceptAsync(NotificationTemplateKeys.IepSessionChangeProposed, IepMessageWrites.SessionLinkTo(sessionId), waiting, ct);
    }

    /// <summary>The same for the proposals to remove a file of the session, with <see cref="SessionFileRemovalDecided"/>.</summary>
    public async Task MarkFileRemovalsAsync(Guid sessionId, CancellationToken ct)
    {
        Guid[] waiting = await db.SessionFileRemovals.Where(r => r.SessionId == sessionId && r.Status == SessionChangeStatus.Waiting).Select(r => r.Id).ToArrayAsync(ct);
        await marks.MarkHandledExceptAsync(NotificationTemplateKeys.IepFileRemovalProposed, IepMessageWrites.SessionLinkTo(sessionId), waiting, ct);
    }

    /// <summary>That a session was left open too long waits until it is saved for later, signed or undone, or its IEP ended. Each of these raises
    /// <see cref="LeftOpenSessionClosed"/>.</summary>
    /// <param name="toldAnew">It is told of another run now, so what was told before is handled.</param>
    public async Task MarkLeftOpenAsync(Guid sessionId, bool toldAnew, CancellationToken ct)
    {
        bool waits = !toldAnew && await ToldLeftOpen().AnyAsync(s => s.Id == sessionId, ct);
        await marks.MarkHandledExceptAsync(
            NotificationTemplateKeys.IepSessionLeftOpen, IepMessageWrites.SessionLinkTo(sessionId), waits ? [sessionId] : [], ct);
    }

    /// <summary>The sessions that are still open since the run of which was told.</summary>
    private IQueryable<Session> ToldLeftOpen() =>
        db.Sessions.Where(s => db.LeftOpenNotices.Any(n => n.SessionId == s.Id && n.RunningSince == s.RunningSince));

    /// <summary>What was told when Pending objectives came into this state is handled for those that are no longer in it.</summary>
    /// <param name="again">One that came into it again: what was told before is handled too, because it is told anew.</param>
    public async Task MarkPendingObjectivesAsync(Guid iepId, OwnTextState state, Guid? again, CancellationToken ct)
    {
        Guid[] waiting = await db.Ieps.Where(i => i.Id == iepId && (i.Status == IepStatus.Draft || i.Status == IepStatus.Active))
            .SelectMany(i => i.Objectives).Where(o => o.OwnText == state && o.Id != again).Select(o => o.Id).ToArrayAsync(ct);
        string key = state == OwnTextState.Waiting ? NotificationTemplateKeys.IepPendingObjectiveSent : NotificationTemplateKeys.IepPendingObjectiveRejected;
        await marks.MarkHandledExceptAsync(key, IepMessageWrites.LinkTo(iepId), waiting, ct);
    }

    /// <summary>That the mastery rule of an objective is met waits while it is Rule met and the IEP is Active.</summary>
    /// <param name="again">One that became Rule met once more: what was told before is handled, because it is told anew.</param>
    public Task MarkRuleMetAsync(Guid iepId, Guid? again, CancellationToken ct) =>
        MarkObjectivesAsync(NotificationTemplateKeys.IepRuleMet, iepId, o => o.Status == IepObjectiveStatus.RuleMet, again, ct);

    /// <summary>That the rule of a Mastered objective is no longer met waits until it is met again, or the objective is reopened.</summary>
    /// <param name="again">As on <see cref="MarkRuleMetAsync"/>.</param>
    public Task MarkRuleNoLongerMetAsync(Guid iepId, Guid? again, CancellationToken ct) =>
        MarkObjectivesAsync(NotificationTemplateKeys.IepRuleNoLongerMet, iepId, o => o.RuleSinceMastery == MasteryRuleState.NoLongerMet, again, ct);

    /// <summary>That a follow-up check does not reach the target waits until it does, or the objective is reopened.</summary>
    /// <param name="again">As on <see cref="MarkRuleMetAsync"/>.</param>
    public Task MarkCheckNotReachedAsync(Guid iepId, Guid? again, CancellationToken ct) =>
        MarkObjectivesAsync(NotificationTemplateKeys.IepCheckNotReached, iepId, o => o.IsCheckNotReached, again, ct);

    /// <summary>The flags of an Active IEP that somebody has to answer or dismiss.</summary>
    public IQueryable<ReviewFlag> ReviewFlagsToAnswer(Guid iepId) => db.ReviewFlags.AsNoTracking().Where(ReviewFlag.Waiting).Where(f =>
        db.Objectives.Any(o => o.Id == f.ObjectiveId && o.IepId == iepId && db.Ieps.Any(i => i.Id == iepId && i.Status == IepStatus.Active)));

    /// <summary>That an objective needs review waits until somebody answers or dismisses the flag, or it clears by itself, and once more when it waits again after an answer.
    /// Each flag waits by itself.</summary>
    /// <param name="again">One that is told now: what was told of it before is handled.</param>
    public async Task MarkReviewFlagsAsync(Guid iepId, Guid? again, CancellationToken ct)
    {
        var waiting = await ReviewFlagsToAnswer(iepId).Where(f => f.Id != again).Select(f => new { f.Id, f.Kind }).ToListAsync(ct);
        foreach (ReviewFlagKind kind in Enum.GetValues<ReviewFlagKind>())
        {
            await marks.MarkHandledExceptAsync(
                ReviewFlagNotification.KeyOf(kind), IepMessageWrites.LinkTo(iepId), [.. waiting.Where(f => f.Kind == kind).Select(f => f.Id)], ct);
        }
    }

    /// <summary>What was told with this key is handled, but for the objectives of an Active IEP that still wait.</summary>
    private async Task MarkObjectivesAsync(string key, Guid iepId, Expression<Func<IepObjective, bool>> waits, Guid? again, CancellationToken ct)
    {
        Guid[] waiting = await db.Ieps.Where(i => i.Id == iepId && i.Status == IepStatus.Active)
            .SelectMany(i => i.Objectives).Where(waits).Where(o => o.Id != again).Select(o => o.Id).ToArrayAsync(ct);
        await marks.MarkHandledExceptAsync(key, IepMessageWrites.LinkTo(iepId), waiting, ct);
    }

    /// <summary>It waits while someone who is not on the care team is responsible for an objective that is worked on.</summary>
    public async Task MarkReassignedAsync(Guid studentId, Guid iepId, CancellationToken ct)
    {
        Guid[] responsible = await db.Ieps.Where(i => i.Id == iepId && (i.Status == IepStatus.Draft || i.Status == IepStatus.Active))
            .SelectMany(i => i.Objectives).Where(o => o.Status != IepObjectiveStatus.Mastered && o.Status != IepObjectiveStatus.Stopped && o.ResponsibleId != null)
            .Select(o => o.ResponsibleId!.Value).Distinct().ToArrayAsync(ct);
        bool waits = responsible.Except((await careTeams.GetMembersAsync([studentId], ct)).Select(m => m.UserId)).Any();
        await MarkAsync(NotificationTemplateKeys.IepObjectivesToReassign, iepId, waits, ct);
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

/// <summary>The same when an IEP ended. One that ends because the next one is activated has no <see cref="IepEdited"/>.</summary>
internal sealed class IepEndedWorkHandler(IepWorkWrites work) : IIntegrationEventHandler<IepEnded>
{
    public async Task HandleAsync(IepEnded e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        await work.MarkDoneAsync(e.StudentId, e.IepId, ct);
    }
}

/// <summary>Diagnosis raises it too when someone joins the care team or is back on it, by being added or by being given a section. A provider
/// can have access again with it.</summary>
internal sealed class BackOnCareTeamHandler(IepDbContext db, IStudentDirectory students, IepWorkWrites work) : IIntegrationEventHandler<SupervisorWorkChanged>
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
        StudentSummary student = (await students.GetAsync([e.StudentId], ct)).Single();
        foreach (Guid iep in ieps)
        {
            await work.MarkReassignedAsync(e.StudentId, iep, ct);
            await work.MarkProvidersAsync(student, iep, ct);
        }
    }
}
