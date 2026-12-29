using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Application.Features.Ieps;

/// <summary>A proposed change of a session, or a proposal to remove one of its files, that waits for a Supervisor.</summary>
/// <param name="Number">Of the session, in the service.</param>
/// <param name="HeldDate">Of the session, as it counts now. Only an Incomplete one can be without it, and of that only a file waits.</param>
/// <param name="IsOfFile">It is about a file.</param>
internal sealed record WaitingChange(
    Guid Id, Guid SessionId, PickedEntry Service, int Number, DateOnly? HeldDate, Guid By, DateTimeOffset At, bool IsOfFile);

internal sealed class WaitingChangeReads(IepDbContext db)
{
    /// <summary>Those of the whole IEP, the oldest first.</summary>
    public async Task<IReadOnlyList<WaitingChange>> OfAsync(Guid iepId, CancellationToken ct)
    {
        var proposed = db.SessionChanges.Where(c => c.Status == SessionChangeStatus.Waiting).Select(c => new { c.Id, c.SessionId, c.MadeBy, c.MadeAt, IsOfFile = false })
            .Concat(db.SessionFileRemovals.Where(r => r.Status == SessionChangeStatus.Waiting)
                .Select(r => new { r.Id, r.SessionId, r.MadeBy, r.MadeAt, IsOfFile = true }));
        return
        [
            .. (await (
                from c in proposed
                join s in db.Sessions on c.SessionId equals s.Id
                join v in db.SessionServices on s.SessionServiceId equals v.Id
                where v.IepId == iepId
                orderby c.MadeAt, c.Id
                select new { c.Id, c.SessionId, v.ServiceId, v.ServiceCode, v.ServiceNameAr, v.ServiceNameEn, s.Number, s.HeldDate, c.MadeBy, c.MadeAt, c.IsOfFile })
                .ToListAsync(ct))
            .Select(c => new WaitingChange(
                c.Id, c.SessionId, new PickedEntry(c.ServiceId, c.ServiceCode, c.ServiceNameAr, c.ServiceNameEn), c.Number, c.HeldDate, c.MadeBy, c.MadeAt, c.IsOfFile)),
        ];
    }
}
