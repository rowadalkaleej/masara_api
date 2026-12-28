using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>The one rule for how many sessions there are: on an Active IEP a session service has as many as its total says. Every edit that can change
/// the total, the provider or the length of a service calls it before it saves, under the lock of the student's IEPs. One that has ended gets no new
/// sessions, and can lose some. Recorded ones are never removed or changed. A Draft has none.</summary>
internal sealed class SessionWrites(IepDbContext db, SessionGroupWrites groups, BranchDateReads dates, IepReads ieps)
{
    /// <summary>For every session service of the IEP.</summary>
    public async Task<Result<IReadOnlyList<IepChange>>> FollowAllAsync(IepToChange edit, IReadOnlyList<DateOnly>? confirmedDays, CancellationToken ct) =>
        await FollowAsync(
            edit, await db.SessionServices.Where(s => s.IepId == edit.Iep.Id).OrderBy(s => s.AddedAt).ThenBy(s => s.Id).ToListAsync(ct), confirmedDays, ct);

    /// <summary>For these services, as the edit leaves them. It saves nothing, so a refusal leaves everything as it was.</summary>
    /// <param name="confirmedDays">The days that may go with their sessions, one for each session. A day that was set since the Supervisor looked is not
    /// among them, and refuses the edit.</param>
    /// <returns>What the history says of it: how many sessions a service has, and how many went to another provider.</returns>
    public async Task<Result<IReadOnlyList<IepChange>>> FollowAsync(
        IepToChange edit, IReadOnlyCollection<SessionService> services, IReadOnlyList<DateOnly>? confirmedDays, CancellationToken ct)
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
        SessionSet[] sets =
        [
            .. services.Select(s => new SessionSet(s, [.. sessions[s.Id]], s.TotalIn(edit.Iep.StartDate, edit.Iep.EndDate)!.Value, placed, today)),
        ];
        if (Array.Find(sets, s => s.Service.TotalByHand < s.Recorded) is { } below)
        {
            return IepErrors.TotalBelowRecorded(below.Recorded);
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

        await groups.FollowAsync(ct);
        return Result.Success<IReadOnlyList<IepChange>>(changes);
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
