using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Application.Features.Ieps;

/// <summary>A proposed change of a session that waits for a Supervisor.</summary>
/// <param name="Number">Of the session, in the service.</param>
/// <param name="HeldDate">Of the session, as it counts now.</param>
internal sealed record WaitingChange(Guid Id, Guid SessionId, PickedEntry Service, int Number, DateOnly HeldDate, Guid By, DateTimeOffset At);

internal sealed class WaitingChangeReads(IepDbContext db)
{
    /// <summary>Those of the whole IEP, the oldest first.</summary>
    public async Task<IReadOnlyList<WaitingChange>> OfAsync(Guid iepId, CancellationToken ct) =>
    [
        .. (await (
            from c in db.SessionChanges
            join s in db.Sessions on c.SessionId equals s.Id
            join v in db.SessionServices on s.SessionServiceId equals v.Id
            where v.IepId == iepId && c.Status == SessionChangeStatus.Waiting
            orderby c.MadeAt, c.Id
            select new { c.Id, c.SessionId, v.ServiceId, v.ServiceCode, v.ServiceNameAr, v.ServiceNameEn, s.Number, s.HeldDate, c.MadeBy, c.MadeAt }).ToListAsync(ct))
        .Select(c => new WaitingChange(
            c.Id, c.SessionId, new PickedEntry(c.ServiceId, c.ServiceCode, c.ServiceNameAr, c.ServiceNameEn), c.Number, c.HeldDate!.Value, c.MadeBy, c.MadeAt)),
    ];
}
