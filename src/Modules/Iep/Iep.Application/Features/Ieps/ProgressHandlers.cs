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

        Guid[] ids = [.. objectives.Select(o => o.Id)];
        var results = (await (
            from r in db.SessionResults.AsNoTracking()
            join s in db.Sessions on r.SessionId equals s.Id
            where ids.Contains(r.ObjectiveId) && s.Status == SessionStatus.Complete
            select new { Result = r, s.HeldDate, s.Number }).ToListAsync(ct)).ToLookup(r => r.Result.ObjectiveId);
        return objectives.ToDictionary(o => o.Id, o => ObjectiveProgress.Of(
            ProgressTerms.Of(o), results[o.Id].Select(r => new ObjectiveResult(r.Result.SessionId, r.HeldDate!.Value, r.Number, r.Result.Value))));
    }

    /// <summary>Of a goal or of the IEP. A Pending objective is no part of either yet.</summary>
    /// <param name="progress">Of each of the objectives.</param>
    public static ProgressAverage AverageOf(IEnumerable<IepObjective> objectives, IReadOnlyDictionary<Guid, ObjectiveProgress> progress) =>
        ProgressAverage.Of(objectives.Where(o => !o.IsPending).Select(o => (o.Status, progress[o.Id].Percent)));

    public static IepObjectiveProgress ItemOf(ObjectiveProgress p) =>
        new(ObjectiveProgress.Shown(p.Percent), p.BasedOn, p.Latest is { } latest ? new IepLatestResult(latest.Shown, latest.HeldDate) : null);

    public static IepProgressAverage ItemOf(ProgressAverage average) => new(ObjectiveProgress.Shown(average.Percent), average.Mastered, average.Total);
}

/// <summary>The one place where the status of an objective follows its sessions. Whoever calls it has the lock of the student's IEPs.</summary>
internal sealed class ProgressWrites(IepDbContext db, ProgressReads progress, TimeProvider clock)
{
    /// <summary>Works the status of these objectives out again, and tells when one became Rule met or is no longer. After every change of what counts: a
    /// session that is Complete now or says something else, and an objective with another target, rule, direction, minimum of attempts or baseline. The caller
    /// has saved the session, and saves what this changes.</summary>
    /// <param name="by">Who caused it.</param>
    public async Task FollowProgressAsync(IndividualPlan iep, IReadOnlyCollection<Guid> objectiveIds, Guid by, CancellationToken ct)
    {
        List<IepObjective> objectives = await db.Objectives.Where(o => objectiveIds.Contains(o.Id)).ToListAsync(ct);
        IReadOnlyDictionary<Guid, ObjectiveProgress> now = await progress.OfAsync(objectives, ct);
        foreach (IepObjective objective in objectives.Where(o => o.Follow(now[o.Id])))
        {
            Tell(iep, objective, by);
        }
    }

    /// <summary>What was told of the objectives that are Rule met was handled by the end of the IEP. It is reopened, so they wait again.</summary>
    public async Task TellRuleMetAgainAsync(IndividualPlan iep, CancellationToken ct)
    {
        foreach (IepObjective objective in await db.Objectives.Where(o => o.IepId == iep.Id && o.Status == IepObjectiveStatus.RuleMet).ToListAsync(ct))
        {
            Tell(iep, objective, by: null);
        }
    }

    private void Tell(IndividualPlan iep, IepObjective objective, Guid? by) => db.Outbox().Enqueue(new ObjectiveRuleMetChanged(
        Guid.CreateVersion7(), clock.GetUtcNow(), iep.Id, iep.StudentId, objective.Id, objective.Status == IepObjectiveStatus.RuleMet, by));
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
            [.. now.Points.Select(p => new IepChartPoint(p.SessionId, p.HeldDate, p.Shown, p.IsBelowMinimum))],
            [
                .. marks.Skip(Array.FindLastIndex(marks, m => m.Kind == ObjectiveMarkKind.Measure) + 1).Select(m => new IepChartChange(
                    BranchDateReads.DateIn(zone, m.At), m.Kind.ToString(), m.Value,
                    m.MasterySessions is { } sessions ? new IepMasteryRule(sessions, m.MasteryConsecutive!.Value) : null)),
            ]);
    }
}

/// <summary>Tells the Supervisors of the student's branch and who is responsible for the objective that its mastery rule is met, but not who caused it. Not when
/// it is no longer met by now, or when somebody decided about the objective. That it is no longer met is told to nobody: what they were told is handled.</summary>
internal sealed class ObjectiveRuleMetNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages)
    : IIntegrationEventHandler<ObjectiveRuleMetChanged>
{
    public async Task HandleAsync(ObjectiveRuleMetChanged e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        await work.MarkRuleMetAsync(e.IepId, e.IsMet ? e.ObjectiveId : null, ct);
        if (e.IsMet && await db.Objectives.AsNoTracking().SingleOrDefaultAsync(
            o => o.Id == e.ObjectiveId && o.Status == IepObjectiveStatus.RuleMet && db.Ieps.Any(i => i.Id == o.IepId && i.Status == IepStatus.Active), ct)
            is { } objective)
        {
            await messages.ToSupervisorsAsync(
                e.StudentId, e.IepId, NotificationTemplateKeys.IepRuleMet, e.By, ct, subjectId: e.ObjectiveId, also: objective.ResponsibleId);
        }
    }
}
