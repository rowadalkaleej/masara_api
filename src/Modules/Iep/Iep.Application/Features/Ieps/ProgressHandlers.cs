using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>The progress of objectives, worked out each time from the Complete sessions as they are. Nothing of it is stored but the status
/// (<see cref="ProgressWrites"/>).</summary>
internal sealed class ProgressReads(IepDbContext db)
{
    /// <summary>By objective, in one query however many there are.</summary>
    public async Task<IReadOnlyDictionary<Guid, ObjectiveProgress>> OfAsync(IReadOnlyCollection<IepObjective> objectives, CancellationToken ct)
    {
        if (objectives.Count == 0)
        {
            return new Dictionary<Guid, ObjectiveProgress>();
        }

        ILookup<Guid, ObjectiveResult> results = await ResultsAsync([.. objectives.Select(o => o.Id)], ct);
        return objectives.ToDictionary(o => o.Id, o => ObjectiveProgress.Of(ProgressTerms.Of(o), results[o.Id]));
    }

    /// <summary>What the Complete sessions say about each objective, the follow-up checks too.</summary>
    public async Task<ILookup<Guid, ObjectiveResult>> ResultsAsync(Guid[] objectiveIds, CancellationToken ct) => (await (
        from r in db.SessionResults.AsNoTracking()
        join s in db.Sessions on r.SessionId equals s.Id
        where objectiveIds.Contains(r.ObjectiveId) && s.Status == SessionStatus.Complete
        select new { Result = r, s.HeldDate, s.Number, s.SignedAt, CompletedAt = s.CompletedAt ?? s.SignedAt }).ToListAsync(ct))
        .ToLookup(r => r.Result.ObjectiveId, r => new ObjectiveResult(
            r.Result.SessionId, r.HeldDate!.Value, r.Number, r.Result.Value, r.SignedAt!.Value, r.CompletedAt!.Value, r.Result.CheckOfMastery));

    /// <summary>Of a goal or of the IEP. A Pending objective is no part of either yet.</summary>
    /// <param name="progress">Of each of the objectives.</param>
    public static ProgressAverage AverageOf(IEnumerable<IepObjective> objectives, IReadOnlyDictionary<Guid, ObjectiveProgress> progress) =>
        ProgressAverage.Of(objectives.Where(o => !o.IsPending).Select(o => (o.Status, progress[o.Id].Percent)));

    /// <summary>A Mastered one has no percent: that it is Mastered says how far the student is, whatever the sessions say.</summary>
    /// <param name="p">Of the objective.</param>
    public static IepObjectiveProgress ItemOf(IepObjective objective, ObjectiveProgress p) => objective.Status == IepObjectiveStatus.Mastered
        ? new(null, 0, ResultOf(p.Latest), p.HasResults)
        : new(ObjectiveProgress.Shown(p.Percent), p.BasedOn, ResultOf(p.Latest), p.HasResults);

    public static IepLatestResult? ResultOf(ProgressPoint? point) => point is null ? null : new IepLatestResult(point.Shown, point.HeldDate);

    public static IepProgressAverage ItemOf(ProgressAverage average) => new(ObjectiveProgress.Shown(average.Percent), average.Mastered, average.Total);
}

/// <summary>The one place where the status of an objective follows its sessions, and its flags with it. Whoever calls it has the lock of the student's IEPs.</summary>
internal sealed class ProgressWrites(IepDbContext db, ProgressReads progress, ReviewFlagWrites flags, TimeProvider clock)
{
    /// <summary>Works the status of these objectives out again, and tells when one became Rule met or is no longer. A Mastered one stays Mastered: it is told
    /// when its rule is no longer met, and when its follow-up check does not reach the target. After every change of what counts: a session that is Complete
    /// now or says something else, and an objective with another target, rule, direction, minimum of attempts or baseline. The caller has saved the session,
    /// and saves what this changes.</summary>
    /// <param name="by">Who caused it.</param>
    public async Task FollowProgressAsync(IndividualPlan iep, IReadOnlyCollection<Guid> objectiveIds, Guid by, CancellationToken ct)
    {
        List<IepObjective> objectives = await db.Objectives.Where(o => objectiveIds.Contains(o.Id)).ToListAsync(ct);
        IReadOnlyDictionary<Guid, ObjectiveProgress> now = await progress.OfAsync(objectives, ct);
        foreach (IepObjective objective in objectives)
        {
            Tell(iep, objective, objective.Follow(now[objective.Id], clock.GetUtcNow()), by);
        }

        await flags.FollowAsync(iep, objectives, now, ct);
    }

    /// <summary>What was told of the objectives that wait for a Supervisor, or need review, was handled by the end of the IEP. It is reopened, so they wait
    /// again.</summary>
    /// <param name="iep">With its objectives.</param>
    public async Task TellAgainAsync(IndividualPlan iep, CancellationToken ct)
    {
        foreach (IepObjective objective in await db.Objectives.Where(o => o.IepId == iep.Id && (
            o.Status == IepObjectiveStatus.RuleMet || o.RuleSinceMastery == MasteryRuleState.NoLongerMet || o.IsCheckNotReached)).ToListAsync(ct))
        {
            bool isAboutTheRule = objective.Status == IepObjectiveStatus.RuleMet || objective.RuleSinceMastery == MasteryRuleState.NoLongerMet;
            Tell(iep, objective, new FollowedChange(isAboutTheRule, objective.IsCheckNotReached), by: null);
        }

        await flags.FollowAllAsync(iep, ct, tellAgain: true);
    }

    private void Tell(IndividualPlan iep, IepObjective objective, FollowedChange changed, Guid? by)
    {
        if (changed.Rule)
        {
            db.Outbox().Enqueue(new ObjectiveRuleMetChanged(
                Guid.CreateVersion7(), clock.GetUtcNow(), iep.Id, iep.StudentId, objective.Id,
                objective.Status == IepObjectiveStatus.RuleMet || objective.RuleSinceMastery == MasteryRuleState.Met, by));
        }

        if (changed.Check)
        {
            db.Outbox().Enqueue(new FollowUpCheckChanged(
                Guid.CreateVersion7(), clock.GetUtcNow(), iep.Id, iep.StudentId, objective.Id, !objective.IsCheckNotReached, by));
        }
    }
}

internal sealed class GetObjectiveChartHandler(IepDbContext db, IepAccess access, ProgressReads progress, BranchDateReads dates)
    : IQueryHandler<GetObjectiveChartQuery, IepObjectiveChart>
{
    public async Task<Result<IepObjectiveChart>> HandleAsync(GetObjectiveChartQuery query, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToIepAsync(query.Id, ct);
        if (rights.Right == IepRight.None)
        {
            return IepErrors.IepNotFound;
        }

        if (await db.Objectives.AsNoTracking().Include(o => o.Marks).SingleOrDefaultAsync(o => o.Id == query.ObjectiveId && o.IepId == query.Id, ct)
            is not { } objective)
        {
            return IepErrors.ObjectiveNotFound;
        }

        ObjectiveProgress now = (await progress.OfAsync([objective], ct))[objective.Id];
        TimeZoneInfo zone = await dates.ZoneAsync(rights.Student!.BranchId, ct);
        ObjectiveMark[] marks = [.. objective.Marks.OrderBy(m => m.At).ThenBy(m => m.Kind)];
        return new IepObjectiveChart(
            objective.Id, objective.MeasurementType.ToString(), IepReads.TextOf(objective.UnitAr, objective.UnitEn), ProgressTerms.Of(objective).Direction,
            objective.Baseline, objective.Target,
            [.. now.Points.Select(PointOf)], [.. now.Checks.Select(PointOf)],
            [
                .. marks.Skip(Array.FindLastIndex(marks, m => m.Kind == ObjectiveMarkKind.Measure) + 1).Select(m => new IepChartChange(
                    BranchDateReads.DateIn(zone, m.At), m.Kind.ToString(), m.Value,
                    m.MasterySessions is { } sessions ? new IepMasteryRule(sessions, m.MasteryConsecutive!.Value) : null)),
            ]);
    }

    private static IepChartPoint PointOf(ProgressPoint p) => new(p.SessionId, p.HeldDate, p.Shown, p.IsBelowMinimum);
}

/// <summary>Tells the Supervisors of the student's branch and who is responsible for the objective that its mastery rule is met, but not who caused it. Not when
/// it is no longer met by now, or when somebody decided about the objective. That it is no longer met is told only of a Mastered objective, and to the
/// Supervisors alone: they decide whether to reopen it. Of any other one what they were told is handled.</summary>
internal sealed class ObjectiveRuleMetNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages)
    : IIntegrationEventHandler<ObjectiveRuleMetChanged>
{
    public async Task HandleAsync(ObjectiveRuleMetChanged e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        await work.MarkRuleMetAsync(e.IepId, e.IsMet ? e.ObjectiveId : null, ct);
        await work.MarkRuleNoLongerMetAsync(e.IepId, e.IsMet ? null : e.ObjectiveId, ct);
        if (await db.Objectives.AsNoTracking().SingleOrDefaultAsync(
            o => o.Id == e.ObjectiveId && db.Ieps.Any(i => i.Id == o.IepId && i.Status == IepStatus.Active), ct) is not { } objective)
        {
            return;
        }

        if (e.IsMet && objective.Status == IepObjectiveStatus.RuleMet)
        {
            await messages.ToSupervisorsAsync(
                e.StudentId, e.IepId, NotificationTemplateKeys.IepRuleMet, e.By, ct, subjectId: e.ObjectiveId, also: objective.ResponsibleId);
        }
        else if (!e.IsMet && objective.RuleSinceMastery == MasteryRuleState.NoLongerMet)
        {
            await messages.ToSupervisorsAsync(
                e.StudentId, e.IepId, NotificationTemplateKeys.IepRuleNoLongerMet, e.By, ct, subjectId: e.ObjectiveId);
        }
    }
}

/// <summary>Tells the Supervisors of the student's branch that a follow-up check does not reach the target, but not who caused it. Not when it does by now, or
/// when the objective was reopened. What they were told before is handled either way.</summary>
internal sealed class FollowUpCheckNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages) : IIntegrationEventHandler<FollowUpCheckChanged>
{
    public async Task HandleAsync(FollowUpCheckChanged e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        await work.MarkCheckNotReachedAsync(e.IepId, e.HasReached ? null : e.ObjectiveId, ct);
        if (!e.HasReached && await db.Objectives.AnyAsync(
            o => o.Id == e.ObjectiveId && o.IsCheckNotReached && db.Ieps.Any(i => i.Id == o.IepId && i.Status == IepStatus.Active), ct))
        {
            await messages.ToSupervisorsAsync(
                e.StudentId, e.IepId, NotificationTemplateKeys.IepCheckNotReached, e.By, ct, subjectId: e.ObjectiveId);
        }
    }
}
