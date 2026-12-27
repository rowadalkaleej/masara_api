using BuildingBlocks;
using BuildingBlocks.Messaging;
using Education.Contracts;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>The week of a branch, by the days of the week on which it has school.</summary>
/// <param name="FirstDay">The first school day after the longest break.</param>
/// <param name="LastDay">How many days after it the last school day is.</param>
internal sealed record SchoolWeek(DayOfWeek FirstDay, int LastDay)
{
    private const int Days = 7;

    /// <param name="schoolDays">At least one.</param>
    public static SchoolWeek Of(IReadOnlySet<DayOfWeek> schoolDays)
    {
        // With school on every day the week begins on Sunday, and so does the choice between two breaks of the same length.
        DayOfWeek first = Enumerable.Range(0, Days).Select(d => (DayOfWeek)d).Where(schoolDays.Contains).MaxBy(BreakBefore);
        return new SchoolWeek(first, Enumerable.Range(0, Days).Last(d => schoolDays.Contains(DayAfter(first, d))));

        int BreakBefore(DayOfWeek day) => Enumerable.Range(1, Days - 1).TakeWhile(d => !schoolDays.Contains(DayAfter(day, Days - d))).Count();
    }

    /// <summary>The first day of the first week that still has a school day on or after this day: a weekend belongs to the week that comes.</summary>
    public DateOnly FirstFrom(DateOnly day)
    {
        DateOnly start = day.AddDays(-((day.DayOfWeek - FirstDay + Days) % Days));
        return start.AddDays(LastDay) < day ? start.AddDays(Days) : start;
    }

    private static DayOfWeek DayAfter(DayOfWeek day, int days) => (DayOfWeek)(((int)day + days) % Days);
}

/// <summary>The calendar of weeks on the printed IEP. Nothing of it is stored: it goes by the dates of the IEP, its objectives and its
/// services, and by the calendar that the branch of the student has now.</summary>
internal sealed class IepCalendarReads(IepDbContext db, IBranchCalendar calendar)
{
    /// <summary>What the Ministry's calendar has, however short the IEP is.</summary>
    private const int LeastWeeks = 20;

    /// <summary>Nothing limits the end date of an IEP, so the calendar is cut here.</summary>
    private const int MostWeeks = 100;

    /// <summary>Null when the IEP was never activated.</summary>
    /// <param name="zone">Of the branch of the student.</param>
    public async Task<IepCalendar?> OfAsync(Guid iepId, StudentSummary student, TimeZoneInfo zone, CancellationToken ct)
    {
        IndividualPlan iep = await db.Ieps.AsNoTracking().Include(i => i.Objectives).SingleAsync(i => i.Id == iepId, ct);
        if (iep is not { StartDate: { } first, EndDate: { } last })
        {
            return null;
        }

        // It ran no longer than until somebody ended it.
        last = BranchDateReads.DateIn(zone, iep.EndedAt) is { } endedOn && endedOn < last ? endedOn : last;
        IReadOnlyList<BranchCalendarDay> days = await calendar.GetDaysAsync(student.BranchId, first, first.AddDays(7 * (MostWeeks + 1)), ct);
        var week = SchoolWeek.Of(days.Take(7).Where(d => d.IsSchoolDay).Select(d => d.Date.DayOfWeek).ToHashSet());
        DateOnly weekOne = week.FirstFrom(first);
        IepWeek[] weeks =
        [
            .. Enumerable.Range(0, MostWeeks).Select(w => weekOne.AddDays(7 * w)).TakeWhile((start, w) => w < LeastWeeks || start <= last)
                .Select((start, w) => WeekOf(w + 1, start, start.AddDays(week.LastDay))),
        ];

        List<SessionService> sessions = await db.SessionServices.AsNoTracking().Where(s => s.IepId == iepId).OrderBy(s => s.AddedAt).ThenBy(s => s.Id).ToListAsync(ct);
        List<SupportService> support = await db.SupportServices.AsNoTracking().Where(s => s.IepId == iepId && s.AddedAt != null)
            .OrderBy(s => s.AddedAt).ThenBy(s => s.Id).ToListAsync(ct);
        return new IepCalendar(
            weeks, weekOne.AddDays(7 * MostWeeks) <= last,
            [
                .. IepReads.InOrder(iep.Objectives.Where(o => !o.IsPending))
                    .Select(o => RowOf(o.Id, new IepText(o.PerformanceAr, o.PerformanceEn), null, BranchDateReads.DateIn(zone, o.StoppedAt))),
            ],
            [.. sessions.Select(s => RowOf(s.Id, new IepText(s.ServiceNameAr, s.ServiceNameEn), s.StartDate, s.EndDate))],
            [.. support.Select(s => RowOf(s.Id, new IepText(s.ServiceNameAr, s.ServiceNameEn), s.StartDate, s.EndDate))]);

        // The days start with the first of the IEP, and week 1 can have begun before that.
        IepWeek WeekOf(int number, DateOnly start, DateOnly end)
        {
            BranchCalendarDay[] ofIt = [.. days.Skip(Math.Max(0, start.DayNumber - first.DayNumber)).TakeWhile(d => d.Date <= end).Where(d => d.IsSchoolDay)];
            return new IepWeek(
                number, start, end, ofIt.Count(d => d.DayOffName is null), [.. ofIt.Select(d => d.DayOffName).OfType<string>().Distinct()], start <= last);
        }

        // An empty date is that of the IEP, and only the days within the IEP count.
        IepWeekRow RowOf(Guid id, IepText name, DateOnly? from, DateOnly? to)
        {
            (DateOnly start, DateOnly end) = (from > first ? from.Value : first, to < last ? to.Value : last);
            IepWeek? firstWeek = Array.Find(weeks, w => w.EndDate >= start);
            IepWeek? lastWeek = Array.FindLast(weeks, w => w.StartDate <= end);
            return firstWeek?.Number <= lastWeek?.Number ? new IepWeekRow(id, name, firstWeek?.Number, lastWeek?.Number) : new IepWeekRow(id, name, null, null);
        }
    }
}

/// <summary>The print is logged first, like the opening of a file: from there on the platform does not know who reads it.</summary>
internal sealed class PrintIepHandler(
    IepDbContext db, IepAccess access, IepReads ieps, IepCalendarReads calendars, BranchDateReads dates, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<PrintIepCommand, IepPrint>
{
    public async Task<Result<IepPrint>> HandleAsync(PrintIepCommand command, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.LockIepAsync(command.Id, ct);
        if (IepAccess.RefusalOf(rights, rights.Right == IepRight.Change) is { } refusal)
        {
            return refusal;
        }

        (Guid me, DateTimeOffset now, StudentSummary student) = (user.UserId ?? Guid.Empty, clock.GetUtcNow(), rights.Student!);

        // Somebody can have deleted it while this waited for the lock.
        if (!await db.Ieps.AnyAsync(i => i.Id == command.Id, ct))
        {
            return IepErrors.IepNotFound;
        }

        db.Printings.Add(IepPrinting.Of(command.Id, me, now));
        await db.SaveChangesAsync(ct);

        // Nothing is changed on paper, and the medications are not printed, whoever prints.
        IepItem iep = await ieps.ItemAsync(command.Id, new StudentIepRights(IepRight.Read, student), ct);
        TimeZoneInfo zone = await dates.ZoneAsync(student.BranchId, ct);
        return new IepPrint(
            BranchDateReads.DateIn(zone, now), (await ieps.PeopleAsync([me], ct))[me], OnPaper(iep),
            await calendars.OfAsync(command.Id, student, zone, ct));
    }

    /// <summary>A suggestion and a Pending objective are no part of the IEP. The points of a Pending one are printed as those without an
    /// objective. The reviews and the consultation are not for the guardians, and a printed copy can reach them.</summary>
    private static IepItem OnPaper(IepItem iep)
    {
        IepConsultationLog consultation = iep.Sections.Consultation;
        return iep with
        {
            AcademicServices = [.. iep.AcademicServices.Select(GoalOf)],
            SkillServices = [.. iep.SkillServices.Select(GoalOf)],
            Services = iep.Services with { SuggestedSupportServices = [], ResponsibleWithoutService = [] },
            Accommodations = iep.Accommodations with { Suggested = [] },
            Reviews = new IepReviews([], CanRecord: false),
            Sections = iep.Sections with
            {
                Consultation = consultation with { Section = consultation.Section with { IsShown = false, HasEntry = false }, Entries = [] },
            },
        };

        static IepGoalItem GoalOf(IepGoalItem goal) => goal with
        {
            Objectives = [.. goal.Objectives.Where(o => !o.IsPending)],
            PointsWithoutObjective = [.. goal.PointsWithoutObjective, .. goal.Objectives.Where(o => o.IsPending).SelectMany(o => o.Points)],
        };
    }
}

internal sealed class ListIepPrintingsHandler(IepDbContext db, IepAccess access, IepReads ieps)
    : IQueryHandler<ListIepPrintingsQuery, IReadOnlyList<IepPrintingItem>>
{
    public async Task<Result<IReadOnlyList<IepPrintingItem>>> HandleAsync(ListIepPrintingsQuery query, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToIepAsync(query.Id, ct);
        if (IepAccess.RefusalOf(rights, rights.Right == IepRight.Change) is { } refusal)
        {
            return refusal;
        }

        List<IepPrinting> printings = await db.Printings.AsNoTracking().Where(p => p.IepId == query.Id)
            .OrderByDescending(p => p.PrintedAt).ThenByDescending(p => p.Id).ToListAsync(ct);
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(printings.Select(p => p.PrintedBy), ct);
        return printings.ConvertAll(p => new IepPrintingItem(people[p.PrintedBy], p.PrintedAt));
    }
}
