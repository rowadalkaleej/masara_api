using System.Globalization;
using Iep.Application.Features.Ieps;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Domain.Reports;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Iep.Application.Features.Reports;

/// <summary>What a Draft of a report says now.</summary>
/// <param name="Objectives">All that the report is about, also when the guardians are shown no skills.</param>
/// <param name="IsShown">The guardians see something of the IEP.</param>
internal sealed record ReportNow(ReportContent Content, IReadOnlyList<ReportObjective> Objectives, IndividualPlan Iep, bool IsShown);

/// <summary>Works out what a report says, from the IEP and its sessions as they are. Only for one that is not published: what a published one says is stored.</summary>
internal sealed class ReportContentReads(IepDbContext db, ProgressReads progress, BranchDateReads dates)
{
    /// <summary>What tells how an objective stood earlier.</summary>
    private static readonly IepHistoryKind[] AboutObjectives =
    [
        IepHistoryKind.ObjectiveAdded, IepHistoryKind.PendingObjectiveApproved, IepHistoryKind.ObjectiveChanged, IepHistoryKind.BaselineCorrected,
        IepHistoryKind.ObjectiveMastered, IepHistoryKind.ObjectiveReopened,
    ];

    /// <param name="report">With its comments.</param>
    public async Task<ReportNow> OfAsync(ProgressReport report, StudentSummary student, CancellationToken ct)
    {
        IndividualPlan iep = await db.Ieps.AsNoTracking().Include(i => i.Goals).Include(i => i.Objectives).ThenInclude(o => o.Marks)
            .Include(i => i.FamilyPractices).AsSplitQuery().SingleAsync(i => i.Id == report.IepId, ct);
        TimeZoneInfo zone = await dates.ZoneAsync(student.BranchId, ct);
        HashSet<string> parts = [.. iep.PartsSeenByGuardians];
        bool showsProgress = parts.Contains(GuardianPart.Progress);
        bool showsSkills = showsProgress || parts.Contains(GuardianPart.GoalsAndObjectives);

        IepObjective[] objectives =
        [
            .. IndividualPlan.InOrder(iep.Goals).SelectMany(g => IepReads.InOrder(iep.Objectives.Where(o => o.GoalId == g.Id && !o.IsPending))),
        ];
        ObjectiveStories stories = new(
            iep.Objectives, await db.History.AsNoTracking().Where(h => h.IepId == iep.Id && AboutObjectives.Contains(h.Kind))
                .OrderBy(h => h.DoneAt).ThenBy(h => h.Id).ToListAsync(ct), zone);
        ILookup<Guid, ObjectiveResult> results = await progress.ResultsAsync([.. objectives.Select(o => o.Id)], ct);
        bool isFinal = report.Kind == ReportKind.Final;
        IndividualPlan? next = isFinal ? await NextAsync(iep.Id, ct) : null;
        (ObjectiveStory Story, ReportSkill Skill)[] told = [.. objectives.Select(stories.Of).Select(s => (
            Story: s,
            Skill: s.In(report.Period, results[s.Objective.Id], showsProgress, report.Comments.SingleOrDefault(c => c.ObjectiveId == s.Objective.Id)?.Text, isFinal)))
            .Where(s => s.Skill is not null)
            .Select(s => (s.Story, s.Skill! with { CarriesOver = next is null ? null : next.TakenFrom(s.Story.Objective) is not null }))];
        IReadOnlyList<GuardianPractice> practices = parts.Contains(GuardianPart.FamilyRole) ? GuardianIepReads.PracticesOf(iep, objectives) : [];
        return new ReportNow(
            new ReportContent(
                report.Period, new ReportStudent(student.FullNameAr, student.FullNameEn, student.Gender),
                showsSkills
                    ? new ReportHeadline(told.Count(s => s.Story.WasMasteredIn(report.Period)), told.Count(s => s.Skill.Status == SkillStatus.InProgress))
                    : null,
                report.OverallComment, showsSkills ? [.. told.Select(s => s.Skill)] : null,
                practices.Count == 0 ? null : [.. practices.Select(p => new ReportActivity(TextOf(p.Objective), TextOf(p.Instruction)))],
                parts.Contains(GuardianPart.Services) ? await SessionsAsync(report, zone, ct) : null),
            [.. told.Select(s => new ReportObjective(s.Skill.ObjectiveId, s.Skill.Name, s.Skill.Status))], iep, iep.IsVisibleToGuardians);
    }

    /// <summary>What the report is about, also of one that is published: that is stored.</summary>
    public async Task<IReadOnlyList<ReportObjective>> ObjectivesAsync(ProgressReport report, StudentSummary student, CancellationToken ct) =>
        report.Snapshot is { } json ? ReportSnapshot.Read(json).Objectives : (await OfAsync(report, student, ct)).Objectives;

    /// <summary>The IEP that comes after this one, with its objectives. Null also while it is a Draft for which nobody has chosen what goes on.</summary>
    private Task<IndividualPlan?> NextAsync(Guid iepId, CancellationToken ct) => db.Ieps.AsNoTracking().Include(i => i.Objectives)
        .Where(i => i.PreparedFromId == iepId && i.Status != IepStatus.Cancelled && (i.ObjectivesChosenAt != null || i.Status != IepStatus.Draft))
        .OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id).FirstOrDefaultAsync(ct);

    private async Task<ReportSessions> SessionsAsync(ProgressReport report, TimeZoneInfo zone, CancellationToken ct)
    {
        var sessions = await db.Sessions.AsNoTracking().OfIep(db, report.IepId)
            .Where(s => s.Status != SessionStatus.Planned || s.PlannedDate >= report.FirstDay && s.PlannedDate <= report.LastDay)
            .Select(s => new { s.Status, s.HeldDate, s.PlannedDate, s.NotHeldReason, s.NotHeldAt }).ToListAsync(ct);
        return ReportSessions.Of(
            report.Period,
            sessions.Select(s => new SessionOfReport(s.Status, s.HeldDate, s.PlannedDate, s.NotHeldReason, BranchDateReads.DateIn(zone, s.NotHeldAt))));
    }

    private static BilingualText TextOf(IepText text) => new(text.Ar, text.En);

    /// <summary>What happened to the objectives of an IEP, from their marks and the history.</summary>
    /// <param name="all">With their marks.</param>
    /// <param name="history">Of <see cref="AboutObjectives"/>, the first line first. A line names an objective by its performance only.</param>
    /// <param name="zone">Of the branch of the student.</param>
    private sealed class ObjectiveStories(IReadOnlyList<IepObjective> all, IReadOnlyList<IepHistoryEntry> history, TimeZoneInfo zone)
    {
        private readonly (IepHistoryEntry Line, IReadOnlyList<IepChange> Changes)[] lines = [.. history.Select(h => (h, h.ReadChanges()))];

        public ObjectiveStory Of(IepObjective o)
        {
            ObjectiveMark[] marks = [.. o.Marks.OrderBy(m => m.At)];
            int measure = Array.FindLastIndex(marks, m => m.Kind == ObjectiveMarkKind.Measure);
            DateTimeOffset? measuredSoSince = measure < 0 ? null : marks[measure].At;
            marks = marks[(measure + 1)..];
            ValueTurn[] baselines = TurnsOf(o, marks, ObjectiveMarkKind.Baseline, "baseline");
            return new ObjectiveStory(
                o, AddedOn(o), BranchDateReads.DateIn(zone, o.StoppedAt), MasteriesOf(o), TurnsOf(o, marks, ObjectiveMarkKind.Target, "target"), baselines)
            {
                BaselineDays = SharesItsName(o)
                    ? [.. baselines.Select((t, i) => new Turn<DateOnly?>(t.On, null, i == baselines.Length - 1 ? o.BaselineOn : null))]
                    : ChangesOf(o, measuredSoSince, "baselineOn", v => DateOnly.ParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture)),
                Minimums = ChangesOf(o, measuredSoSince, "minimumAttempts", v => int.Parse(v, CultureInfo.InvariantCulture)),
                Directions =
                [
                    .. LinesOf(o, measuredSoSince, "direction").Select(l => new Turn<string?>(l.On, l.Change.Before?.Value, l.Change.After?.Value)),
                ],
            };
        }

        /// <summary>Then nobody knows which of them a line is about.</summary>
        private bool SharesItsName(IepObjective o) => all.Count(other => other.Performance == o.Performance) > 1;

        private Turn<T?>[] ChangesOf<T>(IepObjective o, DateTimeOffset? since, string field, Func<string, T> read) where T : struct
        {
            return [.. LinesOf(o, since, field).Select(l => new Turn<T?>(l.On, Read(l.Change.Before), Read(l.Change.After)))];

            T? Read(IepValue? value) => value?.Value is { } text ? read(text) : null;
        }

        /// <summary>Every change of the field, also without a mark. None for an objective that shares its name.</summary>
        /// <param name="since">Only after this moment; null for from the start.</param>
        private IEnumerable<(DateOnly On, IepChange Change)> LinesOf(IepObjective o, DateTimeOffset? since, string field) => SharesItsName(o) ? []
            : lines.Where(l => since is null || l.Line.DoneAt > since).SelectMany(
                l => l.Changes.Where(c => c.Field == field && c.Of == IepValue.Of(o.Performance)), (l, c) => (DateIn(l.Line.DoneAt), c));

        /// <summary>Null also when another objective has the same performance.</summary>
        private DateOnly? AddedOn(IepObjective o) => SharesItsName(o) ? null
            : lines.LastOrDefault(l => o.OwnText is null
                ? l.Line.Kind == IepHistoryKind.ObjectiveAdded && l.Changes.Any(c => c.Field == "objective" && c.After == IepValue.Of(o.Performance))
                : l.Line.Kind == IepHistoryKind.PendingObjectiveApproved && l.Changes.Any(c => c.Of == IepValue.Of(o.Performance))) is { Line: { } line }
                ? DateIn(line.DoneAt) : null;

        private IReadOnlyList<MasteryTurn> MasteriesOf(IepObjective o)
        {
            if (o.MasteryNumber == 0)
            {
                return [];
            }

            List<MasteryTurn> turns = [];
            foreach ((IepHistoryEntry line, IReadOnlyList<IepChange> changes) in lines
                .Where(l => l.Line.Kind is IepHistoryKind.ObjectiveMastered or IepHistoryKind.ObjectiveReopened))
            {
                IepChange[] own = [.. changes.Where(c => c.Of == IepValue.Of(o.Performance))];
                if (own.Any(c => c.Field == "status"))
                {
                    bool isMastered = line.Kind == IepHistoryKind.ObjectiveMastered;
                    turns.Add(new MasteryTurn(
                        isMastered, turns.Count(t => t.IsMastered) + (isMastered ? 1 : 0), line.DoneAt, DateIn(line.DoneAt),
                        isMastered ? Array.Find(own, c => c.Field == "reason")?.After?.Value : null));
                }
            }

            // With two objectives of the same performance the lines can be of either. Then only what the objective itself keeps is known: the last of each.
            return turns.Count(t => t.IsMastered) == o.MasteryNumber && all.Count(other => other.Performance == o.Performance && other.MasteryNumber > 0) == 1
                ? turns : KeptOn(o);
        }

        private MasteryTurn[] KeptOn(IepObjective o)
        {
            List<MasteryTurn> turns = [];
            if (o.ReopenedAt is { } reopenedAt)
            {
                turns.Add(new MasteryTurn(false, o.MasteryNumber - (o.MasteredAt is null ? 0 : 1), reopenedAt, DateIn(reopenedAt), null));
            }

            if (o.MasteredAt is { } masteredAt)
            {
                turns.Add(new MasteryTurn(true, o.MasteryNumber, masteredAt, DateIn(masteredAt), o.MasteryReason));
            }

            return [.. turns];
        }

        /// <summary>A mark has what the value was from then on. What it was before the first one is in the line of the same edit, which has the same moment, and so
        /// is the reason of each target.</summary>
        private ValueTurn[] TurnsOf(IepObjective o, ObjectiveMark[] marks, ObjectiveMarkKind kind, string field)
        {
            ObjectiveMark[] own = Array.FindAll(marks, m => m.Kind == kind);
            return
            [
                .. own.Select((m, i) => new ValueTurn(
                    DateIn(m.At), i > 0 ? own[i - 1].Value : BeforeOf(m), m.Value,
                    kind == ObjectiveMarkKind.Target ? ChangeAt(m, "reason")?.After?.Value : null)),
            ];

            decimal? BeforeOf(ObjectiveMark first) => ChangeAt(first, field) is { } change
                ? change.Before?.Value is { } before ? decimal.Parse(before, CultureInfo.InvariantCulture) : null
                : first.Value;

            IepChange? ChangeAt(ObjectiveMark mark, string name) => lines.Where(l => l.Line.DoneAt == mark.At).SelectMany(l => l.Changes)
                .FirstOrDefault(c => c.Field == name && c.Of == IepValue.Of(o.Performance));
        }

        private DateOnly DateIn(DateTimeOffset moment) => BranchDateReads.DateIn(zone, moment);
    }
}
