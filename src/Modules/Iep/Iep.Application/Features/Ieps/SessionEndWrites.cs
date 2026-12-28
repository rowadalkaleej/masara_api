using BuildingBlocks.Outbox;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Application.Features.Ieps;

/// <summary>What the end of an IEP does to its sessions, and what a reopening gives back. There can be thousands, so each step is one statement. The Drafts
/// and the Incomplete ones stay as they are: that they are unfinished is read from the status of the IEP.</summary>
internal sealed class SessionEndWrites(IepDbContext db, SessionGroupWrites groups, IepReads ieps)
{
    /// <summary>The Planned ones are Not held, no Draft runs any more, and a change that waits is rejected.</summary>
    /// <returns>How many are Not held by this.</returns>
    public async Task<int> EndAsync(IndividualPlan iep, DateTimeOffset now, CancellationToken ct)
    {
        IQueryable<Session> planned = db.Sessions.OfIep(db, iep.Id).Where(s => s.Status == SessionStatus.Planned);
        await groups.LeaveAllAsync(planned, ct);
        int notHeld = await planned.ExecuteUpdateAsync(
            u => u.SetProperty(s => s.Status, SessionStatus.NotHeld).SetProperty(s => s.NotHeldReason, (NotHeldReason?)NotHeldReason.IepEnded)
                .SetProperty(s => s.NotHeldAt, (DateTimeOffset?)now), ct);
        IQueryable<Session> open = db.Sessions.OfIep(db, iep.Id).Where(s => s.RunningSince != null);
        foreach (Session left in (await open.AsNoTracking().ToListAsync(ct)).Where(s => s.IsLeftOpenTooLong(now)))
        {
            db.Outbox().Enqueue(new LeftOpenSessionClosed(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, left.Id));
        }

        await open.ExecuteUpdateAsync(u => u.SetProperty(s => s.RunningSince, (DateTimeOffset?)null), ct);
        await RejectWaitingAsync(iep, now, ct);
        return notHeld;
    }

    /// <summary>Those that the end took are Planned again. Whoever calls it then brings the services to their totals.</summary>
    public Task ReopenAsync(Guid iepId, CancellationToken ct) =>
        db.Sessions.OfIep(db, iepId).Where(s => s.NotHeldReason == NotHeldReason.IepEnded).ExecuteUpdateAsync(
            u => u.SetProperty(s => s.Status, SessionStatus.Planned).SetProperty(s => s.NotHeldReason, (NotHeldReason?)null)
                .SetProperty(s => s.NotHeldAt, (DateTimeOffset?)null), ct);

    private async Task RejectWaitingAsync(IndividualPlan iep, DateTimeOffset now, CancellationToken ct)
    {
        List<SessionChange> waiting = await db.SessionChanges.OfIep(db, iep.Id).Where(c => c.Status == SessionChangeStatus.Waiting)
            .OrderBy(c => c.MadeAt).ThenBy(c => c.Id).ToListAsync(ct);
        if (waiting.Count == 0)
        {
            return;
        }

        Guid[] ids = [.. waiting.Select(c => c.SessionId)];
        Dictionary<Guid, Session> sessions = await db.Sessions.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        Dictionary<Guid, SessionService> services = await db.SessionServices.AsNoTracking().Where(s => s.IepId == iep.Id).ToDictionaryAsync(s => s.Id, ct);
        IReadOnlyDictionary<Guid, IepValue> names = await ieps.NamesAsync(services.Values.Select(s => s.ProviderId), ct);
        foreach (SessionChange change in waiting)
        {
            change.RejectAsEnded(now);
            Session session = sessions[change.SessionId];
            SessionService service = services[session.SessionServiceId];
            db.History.Add(IepHistoryEntry.Of(
                iep.Id, IepHistoryKind.SessionChangeRejected,
                [new IepChange("reasonCode", null, IepValue.Of(change.RejectCode.ToString()), session.Named(service, names[service.ProviderId]))], null, now));
            db.Outbox().Enqueue(new SessionChangeDecided(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, session.Id, change.Id, null));
        }
    }
}
