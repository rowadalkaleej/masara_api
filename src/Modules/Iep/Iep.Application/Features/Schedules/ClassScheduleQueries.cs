using System.Globalization;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using Education.Contracts;
using FluentValidation;
using Iep.Application.Features.Ieps;
using Iep.Contracts.Ieps;
using Iep.Contracts.Schedules;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Schedules;

internal static class ScheduleDates
{
    private static readonly DateOnly First = new(2000, 1, 1);
    private static readonly DateOnly Last = new(2100, 12, 31);

    /// <summary>A day that a calendar can be asked about. Null passes.</summary>
    public static IRuleBuilderOptions<T, DateOnly?> IsInTheCalendar<T>(this IRuleBuilder<T, DateOnly?> rule) => rule.InclusiveBetween(First, Last);

    /// <summary>The first day of a month such as <c>2030-01</c>; null when it is none.</summary>
    public static DateOnly? MonthOf(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly first) && first >= First && first <= Last
            ? first
            : null;
}

internal sealed class GetClassScheduleValidator : AbstractValidator<GetClassScheduleQuery>
{
    public GetClassScheduleValidator() => RuleFor(q => q.Week).IsInTheCalendar();
}

internal sealed class GetClassScheduleHandler(PlannedWeekReads weeks, ClassScheduleReads schedules) : IQueryHandler<GetClassScheduleQuery, ClassScheduleWeek>
{
    public async Task<Result<ClassScheduleWeek>> HandleAsync(GetClassScheduleQuery query, CancellationToken ct = default) =>
        await schedules.WeekAsync(await weeks.OfAsync(query.BranchId, query.Week, ct), ct);
}

internal sealed class GetClassScheduleDaysValidator : AbstractValidator<GetClassScheduleDaysQuery>
{
    public GetClassScheduleDaysValidator()
    {
        RuleFor(q => q.Week).IsInTheCalendar();
        RuleFor(q => q.SessionId).NotNull().When(q => q.StudentId is null);
        RuleFor(q => q.SessionId).Null().WithErrorCode(ValidationErrorCodes.Invalid).WithMessage("Name a session or a student, not both.")
            .When(q => q.StudentId is not null);
    }
}

internal sealed class GetClassScheduleDaysHandler(PlannedWeekReads weeks) : IQueryHandler<GetClassScheduleDaysQuery, IReadOnlyList<ClassScheduleChoice>>
{
    public async Task<Result<IReadOnlyList<ClassScheduleChoice>>> HandleAsync(GetClassScheduleDaysQuery query, CancellationToken ct = default)
    {
        PlannedWeek week = await weeks.OfAsync(query.BranchId, query.Week, ct);
        if (query.SessionId is { } id)
        {
            return week.Find(id) is not { } session ? IepErrors.ScheduleSessionNotFound
                : Result.Success<IReadOnlyList<ClassScheduleChoice>>([ChoiceOf(week, session.Session, session.ToPlan, session)]);
        }

        Guid studentId = query.StudentId!.Value;
        return !week.InBranch.Contains(studentId) ? IepErrors.ScheduleStudentNotFound
            : Result.Success<IReadOnlyList<ClassScheduleChoice>>(
            [
                .. week.Services.Values.Where(s => s.Iep.StudentId == studentId && s.Next is not null)
                    .OrderBy(s => s.Service.ServiceNameEn, StringComparer.Ordinal).ThenBy(s => s.Service.Id)
                    .Select(s => ChoiceOf(week, s.Next!, _ => s.ToPlan(s.Next!), null)),
            ]);
    }

    /// <param name="standing">Null for one that has no day yet. One that has keeps its own, and its Room there, whatever these would say.</param>
    public static ClassScheduleChoice ChoiceOf(PlannedWeek week, Session session, Func<DateOnly, SessionToPlan> toPlan, ScheduledSession? standing)
    {
        Error? never = week.IsOver ? IepErrors.ScheduleWeekOver : session.PlanRefusal;
        return new ClassScheduleChoice(
            session.SessionServiceId, session.Id, session.Number,
            [
                .. week.Week.Days.Where(d => d.Date >= week.Week.First).Select(d =>
                {
                    bool isOwn = d.Date == standing?.Day;
                    SessionToPlan wanted = toPlan(d.Date);
                    Error? refusal = never ?? (isOwn ? null : week.Planning.RefusalOfDay(wanted, d.Date));
                    return new ClassScheduleDayChoice(
                        d.Date, ShownOf(refusal, d),
                        [.. week.Planning.FullRooms(wanted, d.Date).Where(r => !isOwn || r != standing!.Plan.RoomId)]);
                }),
            ]);
    }

    /// <param name="refusal">Null when the session can stand there.</param>
    public static ClassScheduleRefusal? ShownOf(Error? refusal, BranchCalendarDay day) =>
        refusal is null ? null
        : refusal.Code == DayOff ? new ClassScheduleRefusal(refusal.Code, day.DayOffNameAr, day.DayOffNameEn)
        : new ClassScheduleRefusal(refusal.Code, null, null);

    private static readonly string DayOff = IepErrors.SessionDayOff(string.Empty, string.Empty).Code;
}

internal sealed class GetSessionsToPlaceValidator : AbstractValidator<GetSessionsToPlaceQuery>
{
    public GetSessionsToPlaceValidator() => RuleFor(q => q.Week).IsInTheCalendar();
}

internal sealed class GetSessionsToPlaceHandler(PlannedWeekReads weeks, ClassScheduleReads schedules)
    : IQueryHandler<GetSessionsToPlaceQuery, IReadOnlyList<ClassScheduleToPlace>>
{
    public async Task<Result<IReadOnlyList<ClassScheduleToPlace>>> HandleAsync(GetSessionsToPlaceQuery query, CancellationToken ct = default)
    {
        PlannedWeek week = await weeks.OfAsync(query.BranchId, query.Week, ct);
        ClassScheduleWeek shown = await schedules.WeekAsync(week, ct);
        var grades = shown.Grades.Select((g, at) => (g.Id, At: at)).ToDictionary(g => g.Id, g => g.At);

        // The students are by name already, and those without a class come last.
        return Result.Success<IReadOnlyList<ClassScheduleToPlace>>(
        [
            .. shown.Students.OrderBy(s => s.GradeId is { } grade ? grades[grade] : int.MaxValue)
                .SelectMany(s => s.Services).SelectMany(s => ToPlace(week, s.Id, s.Left)),
        ]);
    }

    private static IEnumerable<ClassScheduleToPlace> ToPlace(PlannedWeek week, Guid serviceId, int left)
    {
        for (int i = 0; i < left; i++)
        {
            // Placing always takes the next session. So while that one has no suggestion, the entries after it are about it too.
            ServiceToPlan service = week.Services[serviceId];
            Session next = service.Next!;
            DateOnly? suggested = week.SuggestedDay(service, next);
            yield return new ClassScheduleToPlace(
                serviceId, suggested, GetClassScheduleDaysHandler.ChoiceOf(week, next, _ => service.ToPlan(next), null).Days);
            if (suggested is { } day)
            {
                week = week.With(week.Placed(service, next, new SessionPlan(day, null, SessionPriority.Normal), week.NextOrder(next.HolderId, day)));
            }
        }
    }
}

internal sealed class GetClassScheduleMonthValidator : AbstractValidator<GetClassScheduleMonthQuery>
{
    public GetClassScheduleMonthValidator() =>
        RuleFor(q => q.Month).Must(m => ScheduleDates.MonthOf(m) is not null).WithErrorCode(ValidationErrorCodes.Invalid).WithMessage("Give a month as 2030-01.");
}

internal sealed class GetClassScheduleMonthHandler(IepDbContext db, IStudentDirectory students, IBranchCalendar calendar, BranchDateReads dates)
    : IQueryHandler<GetClassScheduleMonthQuery, ClassScheduleMonth>
{
    public async Task<Result<ClassScheduleMonth>> HandleAsync(GetClassScheduleMonthQuery query, CancellationToken ct = default)
    {
        DateOnly first = ScheduleDates.MonthOf(query.Month)!.Value;
        DateOnly last = first.AddMonths(1).AddDays(-1);
        DateOnly today = await dates.TodayInAsync(query.BranchId, ct);
        IReadOnlyList<BranchCalendarDay> days = await calendar.GetDaysAsync(query.BranchId, first, last, ct);
        var shape = SchoolWeek.Of(days);
        DateOnly[] weeks = [.. Enumerable.Range(0, 7).Select(w => shape.FirstFrom(first).AddDays(7 * w)).TakeWhile(w => shape.StartOfBreakBefore(w) <= last)];
        (DateOnly start, DateOnly end) = (shape.StartOfBreakBefore(weeks[0]), shape.LastOf(weeks[^1]));

        Guid[] inBranch = [.. await students.GetIdsInBranchAsync(query.BranchId, ct)];
        IQueryable<Guid> inForce = ScheduledSessionReads.IdsIn(db, first, last);
        Dictionary<DateOnly, int> sessions = await (
            from s in db.Sessions
            join v in db.SessionServices on s.SessionServiceId equals v.Id
            join i in db.Ieps on v.IepId equals i.Id
            where inForce.Contains(s.Id) && s.Status != SessionStatus.NotHeld && inBranch.Contains(i.StudentId)
            group s by (s.PlannedDate ?? s.HeldDate)!.Value into g
            select new { Day = g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Day, g => g.Count, ct);
        List<DateOnly> places = await (
            from p in db.SchedulePlaces
            join s in db.Sessions on p.SessionId equals s.Id
            join v in db.SessionServices on s.SessionServiceId equals v.Id
            join i in db.Ieps on v.IepId equals i.Id
            where p.BranchId == query.BranchId && p.Day >= start && p.Day <= end && i.Status == IepStatus.Active && inBranch.Contains(i.StudentId)
            select p.Day).ToListAsync(ct);
        List<ClassSchedule> schedules = await db.ClassSchedules.AsNoTracking()
            .Where(s => s.BranchId == query.BranchId && s.FirstDay >= start && s.FirstDay <= end).OrderBy(s => s.FirstDay).ToListAsync(ct);
        return new ClassScheduleMonth(
            today, [.. days.Select(d => new ClassScheduleMonthDay(d.Date, d.IsSchoolDay, d.DayOffNameAr, d.DayOffNameEn, sessions.GetValueOrDefault(d.Date)))],
            [
                .. weeks.Select(w => new BranchWeek(query.BranchId, shape, shape.StartOfBreakBefore(w), w, shape.LastOf(w), [])).Select(w =>
                    new ClassScheduleMonthWeek(
                        w.First, w.Last, ClassScheduleReads.StateOf(schedules.Find(s => w.Has(s.FirstDay))), w.IsOver(today), places.Count(w.Has))),
            ]);
    }
}

internal sealed class ListClassScheduleChangesValidator : AbstractValidator<ListClassScheduleChangesQuery>
{
    public ListClassScheduleChangesValidator() => RuleFor(q => q.Week).IsInTheCalendar();
}

internal sealed class ListClassScheduleChangesHandler(
    IepDbContext db, PlannedWeekReads schedules, BranchWeekReads weeks, BranchDateReads dates, IepReads ieps, IStudentDirectory students)
    : IQueryHandler<ListClassScheduleChangesQuery, PageResponse<ClassScheduleChangeItem>>
{
    public async Task<Result<PageResponse<ClassScheduleChangeItem>>> HandleAsync(ListClassScheduleChangesQuery query, CancellationToken ct = default)
    {
        (int page, int size) = PageResponse<ClassScheduleChangeItem>.Normalize(query.Page, query.PageSize);
        BranchWeek week = await weeks.OfAsync(query.BranchId, query.Week ?? await dates.TodayInAsync(query.BranchId, ct), ct);
        if (await schedules.ScheduleOfAsync(week, ct) is not { } schedule)
        {
            return PageResponse<ClassScheduleChangeItem>.Empty(page, size, 0);
        }

        IQueryable<ClassScheduleChange> changes = db.ClassScheduleChanges.AsNoTracking().Where(c => c.ClassScheduleId == schedule.Id);
        int total = await changes.CountAsync(ct);
        if (!PageWindow.TrySkip(page, size, out int skip))
        {
            return PageResponse<ClassScheduleChangeItem>.Empty(page, size, total);
        }

        List<ClassScheduleChange> found = await changes.OrderByDescending(c => c.ChangedAt).ThenByDescending(c => c.Id).Skip(skip).Take(size).ToListAsync(ct);
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(
            found.SelectMany(c => new[] { c.ChangedBy, c.TeacherId, c.TeacherBeforeId }).OfType<Guid>(), ct);
        var names = (await students.GetAsync(found.Select(c => c.StudentId).OfType<Guid>().Distinct(), ct)).ToDictionary(s => s.Id, IepReads.StudentOf);
        return new PageResponse<ClassScheduleChangeItem>(
        [
            .. found.Select(c => new ClassScheduleChangeItem(
                c.Id, c.Kind.ToString(), people[c.ChangedBy], c.ChangedAt, people[c.TeacherId], c.OrderedDay, c.SessionId,
                c.StudentId is { } student ? names.GetValueOrDefault(student) : null, IepReads.TextOf(c.ServiceNameAr, c.ServiceNameEn), c.SessionNumber,
                PlanOf(c.DayBefore, c.RoomBefore, c.PriorityBefore), PlanOf(c.DayAfter, c.RoomAfter, c.PriorityAfter),
                c.TeacherBeforeId is { } before ? people[before] : null)),
        ], page, size, total);
    }

    private static ClassScheduleLoggedPlan? PlanOf(DateOnly? day, string? room, SessionPriority? priority) =>
        priority is { } known ? new ClassScheduleLoggedPlan(day, room, known.ToString()) : null;
}
