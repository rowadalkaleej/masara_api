using Iep.Domain.Ieps;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Iep.Application.Features.Schedules;

/// <summary>What the Class Schedule goes by of an IEP.</summary>
/// <param name="LastSessionDay">The last day that a session can have; null on a Draft.</param>
internal sealed record ScheduledIep(Guid Id, Guid StudentId, IepStatus Status, DateOnly? LastSessionDay);

/// <summary>A session that stands on a day in a branch: by its planned date, by the held date when it never had a planned date, or by the draft of a Class
/// Schedule.</summary>
/// <param name="Place">Null for one that is in force. Only a session without a planned date has one here.</param>
internal sealed record ScheduledSession(Session Session, SessionService Service, ScheduledIep Iep, SchedulePlace? Place)
{
    public bool IsDraft => Place is not null;

    /// <summary>The group that it stands in, here or by the draft; null for none, and when no other session of it stands on these days.</summary>
    public Guid? GroupId { get; init; }

    /// <summary>The other sessions of the group.</summary>
    public IReadOnlyList<Guid> Together { get; init; } = [];

    public DateOnly Day => Place?.Day ?? Session.PlannedDate ?? Session.HeldDate!.Value;

    /// <summary>What it has now, or would have by the draft.</summary>
    public SessionPlan Plan => Place?.Plan ?? Session.Plan with { Day = Day };

    /// <summary>Its number in the list of the teacher's day. A started or held one is locked there.</summary>
    public DayEntry Entry => new(Session.Id, Plan.Priority, Place?.DayOrder ?? Session.DayOrder, !Session.IsPlanned);

    public uint Version => Place?.Version ?? Session.Version;

    /// <summary>What it takes of a day; null when it takes nothing. A place whose session was started meanwhile counts on the day of that, and one that was Not
    /// held on none.</summary>
    public DayMinutes? Minutes => Session.Status == SessionStatus.NotHeld ? null
        : Place is { } place && Session.HeldDate is null
            ? new DayMinutes(Session.Id, place.Day, Session.HolderId, Iep.StudentId, place.RoomId, Session.Minutes, GroupId)
            : new DayMinutes(
                Session.Id, Session.PlannedDate ?? Session.HeldDate!.Value, Session.HolderId, Iep.StudentId, Session.RoomId, Session.Minutes,
                IsDraft ? null : GroupId);

    /// <summary>For the checks of another day, on which it is in no group, or of the one that it has.</summary>
    /// <param name="day">The day that it would get.</param>
    public SessionToPlan ToPlan(DateOnly day) =>
        new(Session.Id, IsDraft ? Session.HolderId : Session.HolderOn(day, Service), Iep.StudentId, Session.Minutes, Iep.LastSessionDay)
        {
            Together = day == Day ? Together : [],
        };
}

/// <summary>What stands on the days of a branch, in a fixed number of queries.</summary>
internal sealed class ScheduledSessionReads(IepDbContext db, IStudentDirectory students)
{
    /// <summary>Those of the students who are in the branch now. A place counts in the branch that planned it, while the IEP is Active.</summary>
    /// <param name="to">Included.</param>
    public async Task<IReadOnlyList<ScheduledSession>> InAsync(Guid branchId, DateOnly from, DateOnly to, CancellationToken ct) =>
        await InAsync(branchId, [.. await students.GetIdsInBranchAsync(branchId, ct)], from, to, ct);

    /// <param name="inBranch">Every student who is in the branch.</param>
    public async Task<IReadOnlyList<ScheduledSession>> InAsync(Guid branchId, Guid[] inBranch, DateOnly from, DateOnly to, CancellationToken ct)
    {
        IQueryable<SchedulePlace> placed = db.SchedulePlaces.AsNoTracking().Where(p => p.BranchId == branchId && p.Day >= from && p.Day <= to);
        IQueryable<Guid> ids = IdsIn(db, from, to).Concat(placed.Select(p => p.SessionId));
        var rows = await (
            from s in db.Sessions
            join v in db.SessionServices on s.SessionServiceId equals v.Id
            join i in db.Ieps on v.IepId equals i.Id
            where ids.Contains(s.Id) && inBranch.Contains(i.StudentId)
            select new
            {
                Session = s, Service = v, i.StudentId, i.Status, i.EndDate, i.GraceDays,
                HasRoomElsewhere = s.Status == SessionStatus.Planned && db.Rooms.Any(r => r.Id == s.RoomId && r.BranchId != branchId),
            }).AsNoTracking().ToListAsync(ct);
        foreach (Session elsewhere in rows.Where(r => r.HasRoomElsewhere).Select(r => r.Session))
        {
            elsewhere.LeaveRoom();
        }

        Dictionary<Guid, SchedulePlace> places = await placed.ToDictionaryAsync(p => p.SessionId, ct);
        List<ScheduledSession> found = [];
        foreach (var row in rows)
        {
            SchedulePlace? place = row.Session.PlannedDate is null && row.Status == IepStatus.Active ? places.GetValueOrDefault(row.Session.Id) : null;
            DateOnly? day = place?.Day ?? row.Session.PlannedDate ?? row.Session.HeldDate;
            if (day >= from && day <= to)
            {
                found.Add(new ScheduledSession(
                    row.Session, row.Service,
                    new ScheduledIep(row.Service.IepId, row.StudentId, row.Status, IndividualPlan.LastSessionDayOf(row.EndDate, row.GraceDays)), place));
            }
        }

        // Of a student who has left the branch nothing stands here, and what is left alone is no group.
        ILookup<Guid, Guid> groups = found.Where(s => GroupOf(s) is not null).ToLookup(s => GroupOf(s)!.Value, s => s.Session.Id);
        return
        [
            .. found.Select(s => GroupOf(s) is { } group && groups[group].Skip(1).Any()
                ? s with { GroupId = group, Together = [.. groups[group].Where(id => id != s.Session.Id)] } : s),
        ];

        static Guid? GroupOf(ScheduledSession s) => s.Place is { } place ? place.GroupId : s.Session.GroupId;
    }

    /// <summary>The sessions that are in force on these days, whatever the branch.</summary>
    /// <param name="to">Included.</param>
    public static IQueryable<Guid> IdsIn(IepDbContext db, DateOnly from, DateOnly to) =>
        db.Sessions.Where(s => s.PlannedDate >= from && s.PlannedDate <= to).Select(s => s.Id)
            .Concat(db.Sessions.Where(s => s.PlannedDate == null && s.HeldDate >= from && s.HeldDate <= to).Select(s => s.Id));
}
