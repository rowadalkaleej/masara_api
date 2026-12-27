using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;

namespace Iep.Application.Features.Ieps;

/// <summary>A session names its service, and only the service names the IEP.</summary>
internal static class SessionQueries
{
    /// <summary>Those of one IEP.</summary>
    public static IQueryable<Session> OfIep(this IQueryable<Session> sessions, IepDbContext db, Guid iepId) =>
        sessions.Where(s => db.SessionServices.Any(v => v.Id == s.SessionServiceId && v.IepId == iepId));

    /// <summary>Those of the sessions of one IEP.</summary>
    public static IQueryable<SessionChange> OfIep(this IQueryable<SessionChange> changes, IepDbContext db, Guid iepId)
    {
        IQueryable<Session> sessions = db.Sessions.OfIep(db, iepId);
        return changes.Where(c => sessions.Any(s => s.Id == c.SessionId));
    }
}
