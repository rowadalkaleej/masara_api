using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Diagnosis.Contracts.SupervisorWork;
using Education.Contracts;
using Identity.Contracts.Users;
using Iep.Application.Features.Ieps;
using Iep.Application.Features.Schedules;
using Iep.Contracts;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Reports;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts.Directory;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Attention;

/// <summary>What waits. The names are sent.</summary>
internal enum AttentionKind
{
    Referral,
    DiagnosisToApprove,
    GuardianUpload,
    DraftIep,
    PendingObjective,
    Suggestion,
    ToReassign,
    SessionChange,
    NeedsRescheduling,
    RuleMet,
    ReportToPublish,
    OverdueConversation,
    NoImprovement,
    NoSession,
    CheckDue,
    SessionLeftOpen,
    IepEnding,
    ReDiagnosisDue,
    ReviewDate,
}

/// <summary>Something that waits, from wherever it comes.</summary>
/// <param name="At">Since when.</param>
/// <param name="On">In place of the moment, when only the day is known.</param>
internal sealed record WaitingItem(AttentionKind Kind, Guid StudentId, Guid SubjectId, Guid? IepId, DateTimeOffset? At, DateOnly? On = null);

/// <summary>The attention lists (glossary: Attention list). Each thing is read where it is kept, as it is now: nothing of the list itself is stored. However many
/// students, the number of queries is the same. It grows only with the branches.</summary>
internal sealed class AttentionReads(
    IepDbContext db, ProgressReads progress, ReassignmentReads reassignments, ReschedulingReads rescheduling, IStudentDirectory students,
    ISupervisorWork diagnosis, IOverdueForSupervisors conversations, IBranchCalendar calendar, BranchDateReads dates, TimeProvider clock)
{
    /// <summary>Nobody has to decide about these. All others wait for a decision.</summary>
    private static readonly HashSet<AttentionKind> WorthALook =
    [
        AttentionKind.NoImprovement, AttentionKind.NoSession, AttentionKind.CheckDue, AttentionKind.SessionLeftOpen, AttentionKind.IepEnding,
        AttentionKind.ReDiagnosisDue, AttentionKind.ReviewDate,
    ];

    /// <summary>Everything that waits for the Supervisors of these branches.</summary>
    public async Task<AttentionList> OfBranchesAsync(IReadOnlyCollection<Guid> branchIds, CancellationToken ct) =>
        await OfStudentsAsync(await students.GetApplicantsAndEnrolledAsync(branchIds, ct), ct);

    /// <summary>The same about these students alone.</summary>
    /// <param name="about">Applicants and enrolled students.</param>
    public async Task<AttentionList> OfStudentsAsync(IReadOnlyList<StudentSummary> about, CancellationToken ct)
    {
        Guid[] ids = [.. about.Select(s => s.Id)];
        IReadOnlyDictionary<Guid, BranchClock> clocks = await dates.ClocksOfAsync(about, clock.GetUtcNow(), ct);
        List<IndividualPlan> ieps = await db.Ieps.AsNoTracking().Include(i => i.Objectives)
            .Where(i => ids.Contains(i.StudentId) && (i.Status == IepStatus.Draft || i.Status == IepStatus.Active)).ToListAsync(ct);
        return ListOf(
            [
                .. (await diagnosis.GetSinceAsync(ids, ct)).Select(w => new WaitingItem(KindOf(w.Kind), w.StudentId, w.SubjectId, null, w.Since)),
                .. await OfConversationsAsync(about, clocks, ct), .. await ReportsAsync(ids, ct), .. OfIeps(ieps, clocks), .. await OfSuggestionsAsync(ieps, ct),
                .. await OfSessionsAsync(ieps, ct), .. await OfObjectivesAsync(ieps, _ => true, clocks, ct), .. await ToReassignAsync(ieps, about, clocks, ct),
                .. await ToRescheduleAsync(ieps, about, clocks, ct),
            ], ieps, about, clocks);
    }

    /// <summary>What waits for one person as a care team member.</summary>
    /// <param name="onCareTeams">The applicants and enrolled students on whose care team they are with access.</param>
    public async Task<AttentionList> OfMemberAsync(Guid userId, IReadOnlyList<StudentSummary> onCareTeams, CancellationToken ct)
    {
        Guid[] ids = [.. onCareTeams.Select(s => s.Id)];
        List<IndividualPlan> ieps = await db.Ieps.AsNoTracking().Include(i => i.Objectives)
            .Where(i => ids.Contains(i.StudentId) && i.Status == IepStatus.Active).ToListAsync(ct);
        IReadOnlyDictionary<Guid, BranchClock> clocks = await dates.ClocksOfAsync(onCareTeams, clock.GetUtcNow(), ct);
        return ListOf(await OfObjectivesAsync(ieps, o => o.ResponsibleId == userId, clocks, ct), ieps, onCareTeams, clocks);
    }

    /// <param name="ieps">Those with the objectives that wait.</param>
    private static AttentionList ListOf(
        IEnumerable<WaitingItem> waiting, IReadOnlyCollection<IndividualPlan> ieps, IReadOnlyList<StudentSummary> students,
        IReadOnlyDictionary<Guid, BranchClock> clocks)
    {
        var wordings = ieps.SelectMany(i => i.Objectives).ToDictionary(o => o.Id, o => new IepText(o.PerformanceAr, o.PerformanceEn));
        var about = students.ToDictionary(s => s.Id);
        ILookup<bool, AttentionItem> items = waiting
            .Select(w => (Of: w, Since: w.On ?? clocks[w.StudentId].DateOf(w.At)!.Value))
            .OrderBy(w => w.Since).ThenBy(w => w.Of.At).ThenBy(w => w.Of.Kind).ThenBy(w => w.Of.SubjectId)
            .ToLookup(w => WorthALook.Contains(w.Of.Kind), w => new AttentionItem(
                w.Of.Kind.ToString(), IepReads.StudentOf(about[w.Of.StudentId]), about[w.Of.StudentId].BranchId, w.Since, w.Of.SubjectId, w.Of.IepId,
                wordings.GetValueOrDefault(w.Of.SubjectId)));
        return new AttentionList([.. items[false]], [.. items[true]]);
    }

    private static AttentionKind KindOf(SupervisorWorkKind kind) => kind switch
    {
        SupervisorWorkKind.Referral => AttentionKind.Referral,
        SupervisorWorkKind.GuardianUpload => AttentionKind.GuardianUpload,
        SupervisorWorkKind.SubmittedDiagnosis => AttentionKind.DiagnosisToApprove,
        SupervisorWorkKind.ReviewDate => AttentionKind.ReviewDate,
        SupervisorWorkKind.ReDiagnosisDue => AttentionKind.ReDiagnosisDue,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "The diagnosis does not say since when this waits."),
    };

    /// <summary>The overdue conversations. What other modules know about a branch is asked here, so that Conversations asks nobody.</summary>
    private async Task<IReadOnlyList<WaitingItem>> OfConversationsAsync(
        IReadOnlyList<StudentSummary> about, IReadOnlyDictionary<Guid, BranchClock> clocks, CancellationToken ct)
    {
        var branchOf = about.ToDictionary(s => s.Id, s => s.BranchId);
        List<WaitingItem> found = [];
        foreach (IGrouping<Guid, WaitingConversation> inBranch in (await conversations.GetWaitingAsync(branchOf.Keys, ct)).GroupBy(c => branchOf[c.StudentId]))
        {
            WaitingConversation[] waiting = [.. inBranch];
            BranchClock there = clocks[waiting[0].StudentId];
            DateOnly first = BranchDateReads.DateIn(there.Zone, waiting.Min(c => c.WaitingSince));
            IReadOnlyList<BranchCalendarDay> days = await calendar.GetDaysAsync(inBranch.Key, first, there.Today, ct);
            IReadOnlySet<Guid> overdue = await conversations.GetOverdueAsync(
                waiting, there.Zone, [.. days.Where(d => d.IsSchoolDay && d.DayOffNameAr is null).Select(d => d.Date)], ct);
            found.AddRange(waiting.Where(c => overdue.Contains(c.ConversationId))
                .Select(c => new WaitingItem(AttentionKind.OverdueConversation, c.StudentId, c.ConversationId, null, c.WaitingSince)));
        }

        return found;
    }

    /// <summary>Also of an IEP that ended.</summary>
    private async Task<IReadOnlyList<WaitingItem>> ReportsAsync(Guid[] studentIds, CancellationToken ct) =>
        await db.ProgressReports.Where(r => r.Status == ReportStatus.Draft)
            .Join(db.Ieps.Where(i => studentIds.Contains(i.StudentId)), r => r.IepId, i => i.Id,
                (r, i) => new WaitingItem(AttentionKind.ReportToPublish, i.StudentId, r.Id, i.Id, r.CreatedAt, null)).ToListAsync(ct);

    /// <summary>The Drafts, and those that are near their end or past it.</summary>
    private static IEnumerable<WaitingItem> OfIeps(IReadOnlyCollection<IndividualPlan> ieps, IReadOnlyDictionary<Guid, BranchClock> clocks)
    {
        foreach (IndividualPlan iep in ieps)
        {
            if (iep.Status == IepStatus.Draft)
            {
                yield return new WaitingItem(AttentionKind.DraftIep, iep.StudentId, iep.Id, iep.Id, iep.CreatedAt);
            }
            else if (iep.PeriodOn(clocks[iep.StudentId].Today) is not null)
            {
                DateOnly notice = iep.EndDate!.Value.AddDays(-iep.NoticeDays);
                yield return new WaitingItem(
                    AttentionKind.IepEnding, iep.StudentId, iep.Id, iep.Id, null, notice > iep.StartDate!.Value ? notice : iep.StartDate.Value);
            }

            foreach (IepObjective objective in iep.Objectives)
            {
                if (objective.OwnText == OwnTextState.Waiting)
                {
                    yield return new WaitingItem(AttentionKind.PendingObjective, iep.StudentId, objective.Id, iep.Id, objective.SentAt);
                }
                else if (iep.Status == IepStatus.Active && objective.RuleMetAt is { } metAt)
                {
                    yield return new WaitingItem(AttentionKind.RuleMet, iep.StudentId, objective.Id, iep.Id, metAt);
                }
            }
        }
    }

    private async Task<IReadOnlyList<WaitingItem>> OfSuggestionsAsync(IReadOnlyCollection<IndividualPlan> ieps, CancellationToken ct)
    {
        var studentOf = ieps.ToDictionary(i => i.Id, i => i.StudentId);
        Guid[] ids = [.. studentOf.Keys];
        return (await db.Suggestions.AsNoTracking().Where(s => ids.Contains(s.IepId) && s.Status == SuggestionStatus.Waiting).ToListAsync(ct))
            .ConvertAll(s => new WaitingItem(AttentionKind.Suggestion, studentOf[s.IepId], s.Id, s.IepId, s.SuggestedAt));
    }

    /// <summary>The proposed changes, and the sessions that are left open too long.</summary>
    private async Task<IReadOnlyList<WaitingItem>> OfSessionsAsync(IReadOnlyCollection<IndividualPlan> ieps, CancellationToken ct)
    {
        var studentOf = ieps.ToDictionary(i => i.Id, i => i.StudentId);
        Guid[] ids = [.. studentOf.Keys];
        var changes = await (
            from c in db.SessionChanges.Where(c => c.Status == SessionChangeStatus.Waiting)
            join s in db.Sessions on c.SessionId equals s.Id
            join v in db.SessionServices.Where(v => ids.Contains(v.IepId)) on s.SessionServiceId equals v.Id
            select new { c.SessionId, v.IepId, c.MadeAt }).ToListAsync(ct);
        var open = await (
            from s in db.Sessions.AsNoTracking().Where(s => s.RunningSince != null)
            join v in db.SessionServices.Where(v => ids.Contains(v.IepId)) on s.SessionServiceId equals v.Id
            select new { Session = s, v.IepId }).ToListAsync(ct);
        DateTimeOffset now = clock.GetUtcNow();
        return
        [
            .. changes.Select(c => new WaitingItem(AttentionKind.SessionChange, studentOf[c.IepId], c.SessionId, c.IepId, c.MadeAt)),
            .. open.Where(o => o.Session.IsLeftOpenTooLong(now))
                .Select(o => new WaitingItem(AttentionKind.SessionLeftOpen, studentOf[o.IepId], o.Session.Id, o.IepId, o.Session.LongestRunEndsAt)),
        ];
    }

    /// <summary>The flags that somebody has to answer and the follow-up checks that are due, which the care team members have too.</summary>
    private async Task<IReadOnlyList<WaitingItem>> OfObjectivesAsync(
        IReadOnlyCollection<IndividualPlan> ieps, Func<IepObjective, bool> which, IReadOnlyDictionary<Guid, BranchClock> clocks, CancellationToken ct)
    {
        var objectives = ieps.Where(i => i.Status == IepStatus.Active).SelectMany(i => i.Objectives.Where(which), (i, o) => (Iep: i, Objective: o))
            .ToDictionary(o => o.Objective.Id);
        Guid[] ids = [.. objectives.Keys];
        List<ReviewFlag> flags = await db.ReviewFlags.AsNoTracking()
            .Where(ReviewFlag.Waiting).Where(f => ids.Contains(f.ObjectiveId)).ToListAsync(ct);
        IepObjective[] toCheck = [.. objectives.Values.Where(o => o.Objective.CheckOn <= clocks[o.Iep.StudentId].Today).Select(o => o.Objective)];
        IReadOnlyDictionary<Guid, ObjectiveProgress> now = await progress.OfAsync(toCheck, ct);
        return
        [
            .. flags.Select(f => new WaitingItem(
                f.Kind == ReviewFlagKind.NoImprovement ? AttentionKind.NoImprovement : AttentionKind.NoSession,
                objectives[f.ObjectiveId].Iep.StudentId, f.ObjectiveId, objectives[f.ObjectiveId].Iep.Id, f.WaitsSince)),
            .. toCheck.Where(o => now[o.Id].Check is null)
                .Select(o => new WaitingItem(AttentionKind.CheckDue, objectives[o.Id].Iep.StudentId, o.Id, o.IepId, null, o.CheckOn)),
        ];
    }

    /// <summary>One that the job did not find yet waits since today.</summary>
    private async Task<IReadOnlyList<WaitingItem>> ToReassignAsync(
        IReadOnlyCollection<IndividualPlan> ieps, IReadOnlyCollection<StudentSummary> about, IReadOnlyDictionary<Guid, BranchClock> clocks, CancellationToken ct)
    {
        Guid[] waiting = [.. await reassignments.WaitingAsync(about, clocks, ct)];
        Dictionary<Guid, DateTimeOffset> since = await db.ReassignmentNotices.Where(n => waiting.Contains(n.IepId)).ToDictionaryAsync(n => n.IepId, n => n.Since, ct);
        return
        [
            .. ieps.Where(i => waiting.Contains(i.Id)).Select(i => new WaitingItem(
                AttentionKind.ToReassign, i.StudentId, i.Id, i.Id, since.TryGetValue(i.Id, out DateTimeOffset at) ? at : clock.GetUtcNow())),
        ];
    }

    /// <summary>One of which nothing says since when waits since today. The rule is asked once for each branch, and not for one without an Active IEP. It also finds
    /// the sessions of students who left, because their IEP stays Active until somebody ends it. These are not among the students of the list.</summary>
    private async Task<IReadOnlyList<WaitingItem>> ToRescheduleAsync(
        IReadOnlyCollection<IndividualPlan> ieps, IReadOnlyCollection<StudentSummary> about, IReadOnlyDictionary<Guid, BranchClock> clocks, CancellationToken ct)
    {
        var withActive = ieps.Where(i => i.Status == IepStatus.Active).Select(i => i.StudentId).ToHashSet();
        List<WaitingItem> found = [];
        foreach (Guid branch in about.Where(s => withActive.Contains(s.Id)).Select(s => s.BranchId).Distinct())
        {
            found.AddRange((await rescheduling.InAsync(branch, ct)).Where(w => withActive.Contains(w.Student.Id)).Select(w => new WaitingItem(
                AttentionKind.NeedsRescheduling, w.Student.Id, w.Session.Id, w.Iep.Id, null, w.WaitingSince ?? clocks[w.Student.Id].Today)));
        }

        return found;
    }
}

/// <summary>By the staff role, as everything about an IEP, and never by a permission.</summary>
internal sealed class GetAttentionListHandler(
    AttentionReads attention, IUserDirectory users, IBranchDirectory directory, IScopeContext scope, ICurrentUser user)
    : IQueryHandler<GetAttentionListQuery, AttentionList>
{
    public async Task<Result<AttentionList>> HandleAsync(GetAttentionListQuery query, CancellationToken ct = default)
    {
        SpecialEducationScope held = await users.GetSpecialEducationScopeAsync(user.UserId ?? Guid.Empty, ct);
        if (held is { IsHeadSupervisor: false, SupervisorBranchIds.Count: 0 })
        {
            return IepErrors.AttentionSupervisorOnly;
        }

        // A deactivated branch is out of reach, by the same question as in IepAccess.
        List<Guid> branches = [];
        foreach (Guid branch in held.IsHeadSupervisor ? (await directory.GetAllAsync(ct)).Select(b => b.Id) : held.SupervisorBranchIds)
        {
            if ((query.BranchId is null || query.BranchId == branch) && await scope.CanAccessBranchAsync(branch, null, ct))
            {
                branches.Add(branch);
            }
        }

        return query.BranchId is not null && branches.Count == 0 ? ScopeErrors.NotFound : await attention.OfBranchesAsync(branches, ct);
    }
}

internal sealed class GetMyAttentionListHandler(IepDbContext db, IepAccess access, AttentionReads attention, ICurrentUser user)
    : IQueryHandler<GetMyAttentionListQuery, AttentionList>
{
    public async Task<Result<AttentionList>> HandleAsync(GetMyAttentionListQuery query, CancellationToken ct = default)
    {
        Guid me = user.UserId ?? Guid.Empty;
        Guid[] responsibleFor = await db.Ieps.Where(i => i.Status == IepStatus.Active && i.Objectives.Any(o => o.ResponsibleId == me))
            .Select(i => i.StudentId).ToArrayAsync(ct);
        return await attention.OfMemberAsync(
            me, [.. (await access.OnCareTeamsAsync(responsibleFor, ct)).Select(r => r.Student!).Where(s => s.IsApplicantOrEnrolled)], ct);
    }
}
