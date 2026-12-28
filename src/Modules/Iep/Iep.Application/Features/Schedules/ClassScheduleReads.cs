using Education.Contracts;
using Iep.Application.Features.Ieps;
using Iep.Contracts.Ieps;
using Iep.Contracts.Schedules;
using Iep.Domain.Ieps;
using Iep.Domain.Rooms;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Iep.Application.Features.Schedules;

/// <summary>Where a session stood or stands: what changed there can concern the sessions beside it.</summary>
/// <param name="RoomId">Null for none.</param>
internal sealed record StoodAt(DateOnly Day, Guid TeacherId, Guid StudentId, Guid? RoomId)
{
    public static StoodAt Of(ScheduledSession session) => new(session.Day, session.Session.HolderId, session.Iep.StudentId, session.Plan.RoomId);

    public bool Concerns(ClassScheduleItem item) =>
        item.Day == Day && (item.TeacherId == TeacherId || item.StudentId == StudentId || RoomId is not null && item.Room?.Id == RoomId);
}

/// <summary>The Class Schedule as the API shows it. All who read it are Supervisors of the branch, and these read what a Draft session says too.</summary>
internal sealed class ClassScheduleReads(
    IepDbContext db, PlannedWeekReads weeks, IepReads ieps, IStudentDirectory students, IEducationDirectory education)
{
    /// <summary>What <see cref="ClassScheduleHeader.State"/> says of a week for which nothing was made.</summary>
    private const string NoSchedule = "None";

    public static string StateOf(ClassSchedule? schedule) => schedule?.Status.ToString() ?? NoSchedule;

    /// <summary>The whole week, however many students in the same number of queries.</summary>
    public async Task<ClassScheduleWeek> WeekAsync(PlannedWeek week, CancellationToken ct)
    {
        Guid[] studentIds = [.. week.Services.Values.Select(s => s.Iep.StudentId).Concat(week.Sessions.Select(s => s.Iep.StudentId)).Distinct()];
        ServiceToPlan[] services = [.. week.Services.Values];
        Guid[] teachers = [.. services.Select(s => s.Service.ProviderId).Concat(week.Sessions.Select(s => s.Session.HolderId)).Distinct()];
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(
            [.. teachers, .. services.Select(s => s.Next?.SubstituteId).Append(week.Schedule?.ApprovedBy).OfType<Guid>()], ct);
        Guid[] roomIds = [.. week.Sessions.Select(s => s.Plan.RoomId).OfType<Guid>().Distinct()];
        Dictionary<Guid, Room> rooms = await db.Rooms.AsNoTracking().Where(r => roomIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
        IReadOnlyDictionary<Guid, GroupSummary> classes = await ClassesAsync(studentIds, ct);
        ClassScheduleItem[] items = ItemsOf(week, rooms);
        ILookup<Guid, ServiceToPlan> servicesOf = services.ToLookup(s => s.Iep.StudentId);
        ILookup<Guid, ScheduledSession> sessionsOf = week.Sessions.ToLookup(s => s.Session.SessionServiceId);
        ClassScheduleStudent[] shown =
        [
            .. (await students.GetAsync(studentIds, ct)).OrderBy(s => s.FullNameAr, StringComparer.Ordinal).ThenBy(s => s.Id).Select(s =>
            {
                GroupSummary? group = classes.GetValueOrDefault(s.Id);
                return new ClassScheduleStudent(
                    s.Id, s.StudentNumber, s.FullNameAr, s.FullNameEn, group?.GradeId, group is null ? null : new IepText(group.NameAr, group.NameEn),
                    group?.ProgramId,
                    [
                        .. servicesOf[s.Id].OrderBy(v => v.Service.ServiceNameEn, StringComparer.Ordinal).ThenBy(v => v.Service.Id)
                            .Select(v => ServiceOf(week, v, sessionsOf[v.Service.Id].Count(), people)),
                    ]);
            }),
        ];
        IReadOnlyList<StructureSummary> grades = await education.GetGradesAsync(shown.Select(s => s.GradeId).OfType<Guid>(), ct);
        IReadOnlyList<ProgramSummary> programs = await education.GetProgramsAsync(shown.Select(s => s.ProgramId).OfType<Guid>(), ct);
        return new ClassScheduleWeek(
            HeaderOf(week, people),
            [
                .. week.Week.Days.Where(d => d.Date >= week.Week.First || Array.Exists(items, i => i.Day == d.Date))
                    .Select(d => new ClassScheduleDay(d.Date, d.IsSchoolDay, d.DayOffName, d.Date < week.Today)),
            ],
            shown, items,
            [
                .. teachers.Select(t => people[t]).OrderBy(p => p.FullName, StringComparer.Ordinal).ThenBy(p => p.Id)
                    .Select(p => new ClassScheduleTeacher(p.Id, p.FullName, p.FullNameEn, TeacherDaysOf(week, p.Id))),
            ],
            [.. grades.Select(g => new ClassScheduleGroup(g.Id, g.NameAr, g.NameEn))],
            [.. programs.Select(p => new ClassScheduleGroup(p.Id, p.NameAr, p.NameEn))], week.Planning.Rooms);
    }

    /// <summary>What a change leaves, read anew after it was saved.</summary>
    /// <param name="before">The week that the change was decided on.</param>
    /// <param name="sessionId">The session that changed; null of an order.</param>
    /// <param name="stood">Where it stood before, or the day that got another order.</param>
    public async Task<ClassScheduleEdit> EditAsync(PlannedWeek before, Guid? sessionId, StoodAt? stood, CancellationToken ct)
    {
        PlannedWeek week = await weeks.OfAsync(before.Week.BranchId, before.Week.First, ct);
        ClassScheduleWeek shown = await WeekAsync(week, ct);
        ScheduledSession? changed = sessionId is { } id ? week.Find(id) : null;
        StoodAt[] places = [.. new[] { stood, changed is null ? null : StoodAt.Of(changed) }.OfType<StoodAt>()];
        return new ClassScheduleEdit(
            shown.Schedule, before.Version, shown.Items.SingleOrDefault(i => i.SessionId == sessionId),
            [
                .. shown.Items.Where(i => i.SessionId != sessionId
                    && Array.Exists(places, p => sessionId is null ? i.Day == p.Day && i.TeacherId == p.TeacherId : p.Concerns(i))),
            ],
            sessionId is null ? null : shown.Students.SingleOrDefault(s => s.Id == places[0].StudentId),
            [.. shown.Teachers.Where(t => Array.Exists(places, p => p.TeacherId == t.Id))]);
    }

    private static ClassScheduleHeader HeaderOf(PlannedWeek week, IReadOnlyDictionary<Guid, IepPerson> people) => new(
        week.Week.First, week.Week.Last, week.Today, week.IsOver, StateOf(week.Schedule), week.Schedule?.Version,
        week.Schedule?.ApprovedBy is { } by ? people[by] : null, week.Schedule?.ApprovedAt, week.Week.Days[0].SchoolDayMinutes);

    private static ClassScheduleItem[] ItemsOf(PlannedWeek week, Dictionary<Guid, Room> rooms)
    {
        List<ClassScheduleItem> items = [];
        foreach (IGrouping<(DateOnly Day, Guid TeacherId), ScheduledSession> list in week.Sessions.GroupBy(s => (s.Day, TeacherId: s.Session.HolderId))
            .OrderBy(g => g.Key.Day).ThenBy(g => g.Key.TeacherId))
        {
            var byId = list.ToDictionary(s => s.Session.Id);
            items.AddRange(DayList.InOrder(list.Select(s => s.Entry)).Select((e, at) => ItemOf(byId[e.SessionId], at + 1)));
        }

        return [.. items];

        ClassScheduleItem ItemOf(ScheduledSession s, int position) => new(
            s.Session.Id, s.Session.SessionServiceId, IepReads.Entry(s.Service.Entry), s.Iep.StudentId, s.Session.Number, s.Session.Status.ToString(), s.Day,
            s.Plan.RoomId is { } room ? new ClassScheduleRoom(room, rooms[room].Name, rooms[room].IsActive) : null, s.Plan.Priority.ToString(), position,
            s.Session.HolderId, s.Session.SubstituteId is not null, s.Session.Minutes, s.IsDraft, CanChange: !week.IsOver && s.Session.IsPlanned,
            CanRemove: !week.IsOver && (s.IsDraft || s.Session.IsPlanned), week.ProblemOf(s), s.Service.IsGroup, s.GroupId, s.Version);
    }

    /// <param name="inWeek">How many of the service stand in the week, whatever became of them.</param>
    private static ClassScheduleService ServiceOf(PlannedWeek week, ServiceToPlan of, int inWeek, IReadOnlyDictionary<Guid, IepPerson> people)
    {
        SessionService service = of.Service;

        // None is left for a week in which the service does not run.
        bool runs = !service.HasEnded(week.Today) && !(service.EndDate < week.Week.First) && !(service.StartDate > week.Week.Last)
            && !(of.Iep.LastSessionDay < week.Week.First);
        return new ClassScheduleService(
            service.Id, IepReads.Entry(service.Entry), people[service.ProviderId], of.Next?.SubstituteId is { } substitute ? people[substitute] : null,
            service.SessionMinutes, service.SessionsPerWeek, runs ? Math.Clamp(service.SessionsPerWeek - inWeek, 0, of.Open) : 0, of.Next is not null);
    }

    private static ClassScheduleTeacherDay[] TeacherDaysOf(PlannedWeek week, Guid teacherId)
    {
        ILookup<DateOnly, DayMinutes> minutes = week.Sessions.Select(s => s.Minutes).OfType<DayMinutes>().Where(m => m.TeacherId == teacherId)
            .ToLookup(m => m.Day);
        return
        [
            .. week.Week.Days.Where(d => d.Date >= week.Week.First || minutes.Contains(d.Date))
                .Select(d => new ClassScheduleTeacherDay(d.Date, minutes[d.Date].Count(), DayMinutes.Of(minutes[d.Date]), week.Planning.IsAbsent(teacherId, d.Date))),
        ];
    }

    /// <summary>The class of each student who has one. Who is enrolled in two years is in that of the current one.</summary>
    private async Task<IReadOnlyDictionary<Guid, GroupSummary>> ClassesAsync(Guid[] studentIds, CancellationToken ct)
    {
        IReadOnlyList<StudentGroup> inGroups = await students.GetGroupsAsync(studentIds, ct);
        var groups = (await education.GetGroupsAsync(inGroups.Select(g => g.GroupId), ct)).ToDictionary(g => g.Id);
        Guid? year = await education.GetCurrentYearAsync(ct);
        return inGroups.Where(g => groups.ContainsKey(g.GroupId)).GroupBy(g => g.StudentId).ToDictionary(
            g => g.Key,
            g => g.OrderByDescending(s => groups[s.GroupId].AcademicYearId == year).ThenBy(s => s.GroupId).Select(s => groups[s.GroupId] with { GradeId = s.GradeId })
                .First());
    }
}
