namespace Iep.Domain.Sessions;

/// <summary>What two sessions cannot have at the same moment, in the order in which a refusal names it.</summary>
internal enum BusyPart
{
    Student,

    /// <summary>Who holds the session.</summary>
    Teacher,
    Room,
}

/// <summary>Whom and what a session takes while it runs.</summary>
/// <param name="TeacherId">Who holds it, also when a Supervisor starts it.</param>
/// <param name="RoomId">Null for none, which is never busy.</param>
/// <param name="GroupId">Null for none. The sessions of a group run together, so they are not in the way of each other.</param>
internal sealed record SessionUse(Guid SessionId, Guid StudentId, Guid TeacherId, Guid? RoomId, Guid? GroupId = null)
{
    public static SessionUse Of(Session session, Guid studentId) => new(session.Id, studentId, session.HolderId, session.RoomId, session.GroupId);

    /// <summary>What this one shares with sessions that run outside its group, each with the one that has it.</summary>
    public IReadOnlyList<(BusyPart Part, SessionUse By)> BusyWith(IReadOnlyCollection<SessionUse> running)
    {
        List<(BusyPart, SessionUse)> busy = [];
        Add(BusyPart.Student, r => r.StudentId == StudentId);
        Add(BusyPart.Teacher, r => r.TeacherId == TeacherId);
        Add(BusyPart.Room, r => RoomId is not null && r.RoomId == RoomId);
        return busy;

        void Add(BusyPart part, Func<SessionUse, bool> shares)
        {
            if (running.Where(r => GroupId is null || r.GroupId != GroupId).FirstOrDefault(shares) is { } by)
            {
                busy.Add((part, by));
            }
        }
    }
}
