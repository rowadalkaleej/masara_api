using BuildingBlocks.Events;
using BuildingBlocks.Outbox;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>Tells the Supervisors of the student's branch that a proposal to remove a file waits. Not when it was decided by now.</summary>
internal sealed class SessionFileRemovalProposedNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages)
    : IIntegrationEventHandler<SessionFileRemovalProposed>
{
    public async Task HandleAsync(SessionFileRemovalProposed e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        if (await db.SessionFileRemovals.AnyAsync(r => r.Id == e.RemovalId && r.Status == SessionChangeStatus.Waiting, ct))
        {
            await messages.ToSupervisorsAsync(
                e.StudentId, e.IepId, NotificationTemplateKeys.IepFileRemovalProposed, e.By, ct, subjectId: e.RemovalId,
                link: IepMessageWrites.SessionLinkTo(e.SessionId));
        }
    }
}

/// <summary>Marks what the Supervisors were told, and tells who proposed it what became of it, as of a change of a session.</summary>
internal sealed class SessionFileRemovalDecidedNotification(IepDbContext db, IepWorkWrites work, IepMessageWrites messages)
    : IIntegrationEventHandler<SessionFileRemovalDecided>
{
    public async Task HandleAsync(SessionFileRemovalDecided e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        await work.MarkFileRemovalsAsync(e.SessionId, ct);
        SessionFileRemoval removal = await db.SessionFileRemovals.AsNoTracking().SingleAsync(r => r.Id == e.RemovalId, ct);
        if (removal.MadeBy == e.By)
        {
            return;
        }

        bool isAccepted = removal.Status == SessionChangeStatus.Accepted;
        await messages.ToOneAsync(
            removal.MadeBy, e.StudentId, e.IepId, null,
            isAccepted ? NotificationTemplateKeys.IepFileRemovalAccepted : NotificationTemplateKeys.IepFileRemovalRejected,
            isAccepted ? null : IepMessageWrites.ReasonOf(removal.RejectReason), ct, IepMessageWrites.SessionLinkTo(e.SessionId));
    }
}

/// <summary>Sees to it that the guardians are told of each file that a Supervisor shows them, once they can see it: at once, or when they come to read its session. Files
/// of one session are told together. Whoever calls it saves.</summary>
internal sealed class SessionFileNewsWrites(IepDbContext db, SessionFileReads files, TimeProvider clock)
{
    /// <summary>After a change of the session or of one of its files.</summary>
    /// <param name="by">Who made it.</param>
    public async Task OfSessionAsync(Session session, IndividualPlan iep, Guid by, CancellationToken ct)
    {
        if (GuardianPart.ShowsSessions(iep) && session.IsReadByGuardians && !session.WasHeldInGroup)
        {
            // Not by the query for what they see: the change is not saved yet.
            Tell(iep, (await db.SessionFiles.Where(SessionFile.IsThere).Where(f => f.SessionId == session.Id).ToListAsync(ct)).Where(f => f.IsShownToGuardians && !f.AreGuardiansTold), by);
        }
    }

    /// <summary>After a change of what the guardians see of the IEP.</summary>
    /// <param name="by">Who made it.</param>
    public async Task OfIepAsync(IndividualPlan iep, Guid by, CancellationToken ct)
    {
        if (GuardianPart.ShowsSessions(iep))
        {
            Tell(iep, await files.SeenByGuardians(iep.Id).Where(f => !f.AreGuardiansTold).ToListAsync(ct), by);
        }
    }

    private void Tell(IndividualPlan iep, IEnumerable<SessionFile> news, Guid by)
    {
        foreach (IGrouping<Guid, SessionFile> ofSession in news.GroupBy(f => f.SessionId))
        {
            foreach (SessionFile file in ofSession)
            {
                file.TellGuardians();
            }

            db.Outbox().Enqueue(new SessionFilesShown(
                Guid.CreateVersion7(), clock.GetUtcNow(), iep.Id, iep.StudentId, ofSession.Key, [.. ofSession.Select(f => f.Id)], by));
        }
    }
}

/// <summary>Tells the guardians that there is a file to see. Not when they do not see it any more by now, and no second time on a day while they have not read
/// the message: they find all of them where it leads.</summary>
internal sealed class SessionFilesShownNotification(IepDbContext db, IepWorkWrites work, SessionFileReads files, IepMessageWrites messages)
    : IIntegrationEventHandler<SessionFilesShown>
{
    public async Task HandleAsync(SessionFilesShown e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        if (await db.Ieps.AsNoTracking().SingleOrDefaultAsync(i => i.Id == e.IepId, ct) is { } iep && GuardianPart.ShowsSessions(iep)
            && await files.SeenByGuardians(e.IepId).AnyAsync(f => e.FileIds.Contains(f.Id), ct))
        {
            await messages.OfSessionFileAsync(e.StudentId, e.By, ct);
        }
    }
}
