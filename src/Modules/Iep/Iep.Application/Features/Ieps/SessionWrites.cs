using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>What an edit does to the number of sessions of a service.</summary>
internal enum SessionNumber
{
    /// <summary>It follows the total: there are more when the total is above it, and fewer only when the edit made the total lower.</summary>
    Follows,

    /// <summary>The edit is about the number itself, so it is brought to the total in each case.</summary>
    Set,

    /// <summary>One more than there are, also when these are more than the total.</summary>
    OneMore,
}

/// <summary>The one rule for how many sessions there are: on an Active IEP a session service has as many as its total says, and can have more until an edit makes
/// the number lower. Every edit that can change the total, the provider or the length of a service calls it before it saves, under the lock of the student's IEPs.
/// One that has ended gets no new sessions, and can lose some. Recorded ones are never removed or changed, and one whose day has come is not removed when it is
/// or was in a group on it. A Draft has none.</summary>
internal sealed class SessionWrites(IepDbContext db, SessionGroupWrites groups, BranchDateReads dates, IepReads ieps)
{
    /// <summary>For every session service of the IEP, whose own dates changed. A session that has a day never goes by that. When its day can no longer hold, a Supervisor
    /// decides on it, so until then there can be more sessions than the total says.</summary>
    public async Task<Result<IReadOnlyList<IepChange>>> FollowAllAsync(IepToChange edit, CancellationToken ct) =>
        await FollowAsync(
            edit, await db.SessionServices.Where(s => s.IepId == edit.Iep.Id).OrderBy(s => s.AddedAt).ThenBy(s => s.Id).ToListAsync(ct), null,
            SessionNumber.Follows, keepsDays: true, ct);

    /// <summary>For these services, as the edit leaves them. It saves nothing, so a refusal leaves everything as it was.</summary>
    /// <param name="confirmedDays">The days that may go with their sessions, one for each session. A day that was set since the Supervisor looked is not
    /// among them, and refuses the edit.</param>
    /// <returns>What the history says of it: how many sessions a service has, and how many went to another provider.</returns>
    public Task<Result<IReadOnlyList<IepChange>>> FollowAsync(
        IepToChange edit, IReadOnlyCollection<SessionService> services, IReadOnlyList<DateOnly>? confirmedDays, CancellationToken ct,
        SessionNumber number = SessionNumber.Follows) =>
        FollowAsync(edit, services, confirmedDays, number, keepsDays: false, ct);

    private async Task<Result<IReadOnlyList<IepChange>>> FollowAsync(
        IepToChange edit, IReadOnlyCollection<SessionService> services, IReadOnlyList<DateOnly>? confirmedDays, SessionNumber number, bool keepsDays,
        CancellationToken ct)
    {
        if (edit.Iep.Status != IepStatus.Active)
        {
            return Result.Success<IReadOnlyList<IepChange>>([]);
        }

        DateOnly today = await dates.TodayAsync(edit.Rights.Student!, ct);
        Guid[] ids = [.. services.Select(s => s.Id)];
        ILookup<Guid, Session> sessions = (await db.Sessions.Where(s => ids.Contains(s.SessionServiceId)).ToListAsync(ct)).ToLookup(s => s.SessionServiceId);
        IReadOnlySet<Guid> placed = (await db.SchedulePlaces.Where(p => db.Sessions.Any(s => s.Id == p.SessionId && ids.Contains(s.SessionServiceId)))
            .Select(p => p.SessionId).ToListAsync(ct)).ToHashSet();
        IReadOnlyDictionary<Guid, int?> before = await StoredTotalsAsync(edit.Iep.Id, ids, ct);
        SessionSet[] sets = [.. services.Select(s => new SessionSet(s, [.. sessions[s.Id]], NumberOf(s), placed, today, keepsDays))];
        if (Array.Find(sets, s => s.Service.TotalByHand < s.Fixed) is { } below)
        {
            return IepErrors.TotalBelowRecorded(below.Fixed);
        }

        DateOnly[] days = [.. sets.SelectMany(s => s.Removed).Select(s => s.PlannedDate).OfType<DateOnly>().Order()];
        if (!AreConfirmed(days, confirmedDays ?? []))
        {
            return IepErrors.SessionsWithDayToRemove(days);
        }

        IReadOnlyDictionary<Guid, IepValue> names = Array.Exists(sets, HasNews)
            ? await ieps.NamesAsync(sets.Where(HasNews).Select(s => s.Service.ProviderId), ct)
            : new Dictionary<Guid, IepValue>();
        List<IepChange> changes = [];
        foreach (SessionSet set in sets)
        {
            if (HasNews(set))
            {
                changes.AddRange(ChangesOf(set, set.Service.Named(names[set.Service.ProviderId])));
            }

            db.Sessions.RemoveRange(set.Removed);
            db.Sessions.AddRange(set.Apply());
        }

        await groups.FollowAsync(edit.Rights.Student!.BranchId, ct);
        return Result.Success<IReadOnlyList<IepChange>>(changes);

        int NumberOf(SessionService service)
        {
            (int total, int there) = (service.TotalIn(edit.Iep.StartDate, edit.Iep.EndDate)!.Value, sessions[service.Id].Count());
            bool makesFewer = number == SessionNumber.Set || total < before.GetValueOrDefault(service.Id);
            return makesFewer ? total : Math.Max(total, number == SessionNumber.OneMore ? there + 1 : there);
        }
    }

    /// <summary>The totals from before the edit, which is not saved yet. A new service has none.</summary>
    private async Task<IReadOnlyDictionary<Guid, int?>> StoredTotalsAsync(Guid iepId, Guid[] serviceIds, CancellationToken ct)
    {
        IndividualPlan iep = await db.Ieps.AsNoTracking().SingleAsync(i => i.Id == iepId, ct);
        return (await db.SessionServices.AsNoTracking().Where(s => serviceIds.Contains(s.Id)).ToListAsync(ct))
            .ToDictionary(s => s.Id, s => s.TotalIn(iep.StartDate, iep.EndDate));
    }

    private static bool AreConfirmed(DateOnly[] days, IReadOnlyList<DateOnly> confirmed)
    {
        ILookup<DateOnly, DateOnly> seen = confirmed.ToLookup(d => d);
        return days.GroupBy(d => d).All(d => d.Count() <= seen[d.Key].Count());
    }

    private static bool HasNews(SessionSet set) => set.CountBefore != set.CountAfter || set.Moved > 0;

    private static IEnumerable<IepChange> ChangesOf(SessionSet set, IepValue of)
    {
        if (set.CountBefore != set.CountAfter)
        {
            yield return new IepChange("sessions", IepValue.Of((decimal?)set.CountBefore), IepValue.Of((decimal?)set.CountAfter), of);
        }

        if (set.Moved > 0)
        {
            yield return new IepChange("sessionsMoved", null, IepValue.Of((decimal?)set.Moved), of);
        }
    }
}
