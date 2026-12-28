using BuildingBlocks.Events;
using BuildingBlocks.Jobs;
using BuildingBlocks.Outbox;
using Iep.Contracts.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>Raises <see cref="SessionLeftOpen"/> once for each run of a session that is left open too long. The notice and its event are saved together, and a second
/// round finds the notice. That the session no longer counts as running does not wait for this: it is worked out from the clock.</summary>
internal sealed class SessionsLeftOpenJob(IepDbContext db, TimeProvider clock) : IPeriodicJob
{
    public string Name => "iep.sessions-left-open";

    public async Task RunAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        var open = await (
            from s in db.Sessions
            join v in db.SessionServices on s.SessionServiceId equals v.Id
            join i in db.Ieps on v.IepId equals i.Id
            where s.RunningSince != null && !db.LeftOpenNotices.Any(n => n.SessionId == s.Id && n.RunningSince == s.RunningSince)
            select new { Session = s, IepId = i.Id, i.StudentId }).AsNoTracking().ToListAsync(ct);
        foreach (var left in open.Where(o => o.Session.IsLeftOpenTooLong(now)))
        {
            db.LeftOpenNotices.Add(LeftOpenNotice.For(left.Session, now));
            db.Outbox().Enqueue(new SessionLeftOpen(
                Guid.CreateVersion7(), now, left.IepId, left.StudentId, left.Session.Id, left.Session.RunningSince!.Value));
        }

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Tells who holds the session and the Supervisors of the student's branch. Not when it was saved by now. What was told of an earlier run is
/// handled.</summary>
internal sealed class SessionLeftOpenNotification(IepDbContext db, IepReads ieps, IepWorkWrites work, IepMessageWrites messages)
    : IIntegrationEventHandler<SessionLeftOpen>
{
    public async Task HandleAsync(SessionLeftOpen e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        if (await db.Sessions.AsNoTracking().SingleOrDefaultAsync(s => s.Id == e.SessionId && s.RunningSince == e.RunningSince, ct) is not { } session)
        {
            return;
        }

        await work.MarkLeftOpenAsync(e.SessionId, toldAnew: true, ct);
        IepPerson teacher = (await ieps.PeopleAsync([session.HolderId], ct))[session.HolderId];
        await messages.ToSupervisorsAsync(
            e.StudentId, e.IepId, NotificationTemplateKeys.IepSessionLeftOpen, null, ct, subjectId: e.SessionId,
            more: new Dictionary<string, string> { ["teacherAr"] = teacher.FullName, ["teacherEn"] = teacher.FullNameEn ?? teacher.FullName },
            link: IepMessageWrites.SessionLinkTo(e.SessionId), also: session.HolderId);
    }
}

internal sealed class LeftOpenSessionClosedHandler(IepWorkWrites work) : IIntegrationEventHandler<LeftOpenSessionClosed>
{
    public async Task HandleAsync(LeftOpenSessionClosed e, CancellationToken ct)
    {
        await work.LockAsync(e.StudentId, ct);
        await work.MarkLeftOpenAsync(e.SessionId, toldAnew: false, ct);
    }
}
