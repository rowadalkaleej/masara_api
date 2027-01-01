using BuildingBlocks;
using BuildingBlocks.Messaging;
using Education.Contracts;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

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
        var week = SchoolWeek.Of(days);
        DateOnly weekOne = week.FirstFrom(first);
        IepWeek[] weeks =
        [
            .. Enumerable.Range(0, MostWeeks).Select(w => weekOne.AddDays(7 * w)).TakeWhile((start, w) => w < LeastWeeks || start <= last)
                .Select((start, w) => WeekOf(w + 1, start, week.LastOf(start))),
        ];

        List<SessionService> sessions = await db.SessionServices.AsNoTracking().Where(s => s.IepId == iepId).OrderBy(s => s.AddedAt).ThenBy(s => s.Id).ToListAsync(ct);
        Guid[] serviceIds = [.. sessions.Select(s => s.Id)];

        // What the end of the IEP took is no longer planned. One that somebody marked as Not held was.
        ILookup<(Guid Service, DateOnly Week), int> withDay = (await db.Sessions
            .Where(s => serviceIds.Contains(s.SessionServiceId) && s.PlannedDate != null && s.NotHeldReason != NotHeldReason.IepEnded)
            .GroupBy(s => new { s.SessionServiceId, s.PlannedDate }).Select(g => new { g.Key.SessionServiceId, g.Key.PlannedDate, Count = g.Count() })
            .ToListAsync(ct)).ToLookup(d => (d.SessionServiceId, week.FirstFrom(d.PlannedDate!.Value)), d => d.Count);
        List<SupportService> support = await db.SupportServices.AsNoTracking().Where(s => s.IepId == iepId && s.AddedAt != null)
            .OrderBy(s => s.AddedAt).ThenBy(s => s.Id).ToListAsync(ct);
        return new IepCalendar(
            weeks, weekOne.AddDays(7 * MostWeeks) <= last,
            [
                .. IepReads.InOrder(iep.Objectives.Where(o => !o.IsPending))
                    .Select(o => RowOf(o.Id, new IepText(o.PerformanceAr, o.PerformanceEn), null, BranchDateReads.DateIn(zone, o.StoppedAt ?? o.MasteredAt))),
            ],
            [
                .. sessions.Select(s => RowOf(s.Id, new IepText(s.ServiceNameAr, s.ServiceNameEn), s.StartDate, s.EndDate))
                    .Select(r => new IepSessionWeekRow(r.Id, r.Name, r.FirstWeek, r.LastWeek, [.. weeks.Select(w => withDay[(r.Id, w.StartDate)].Sum())])),
            ],
            [.. support.Select(s => RowOf(s.Id, new IepText(s.ServiceNameAr, s.ServiceNameEn), s.StartDate, s.EndDate))]);

        // The days start with the first of the IEP, and week 1 can have begun before that.
        IepWeek WeekOf(int number, DateOnly start, DateOnly end)
        {
            BranchCalendarDay[] ofIt = [.. days.Skip(Math.Max(0, start.DayNumber - first.DayNumber)).TakeWhile(d => d.Date <= end).Where(d => d.IsSchoolDay)];
            return new IepWeek(
                number, start, end, ofIt.Count(d => d.DayOffNameAr is null),
                [.. ofIt.Where(d => d.DayOffNameAr is not null).Select(d => new DayOffName(d.DayOffNameAr!, d.DayOffNameEn!)).Distinct()], start <= last);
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
    /// objective. The reviews and the consultation are not for the guardians, and a printed copy can reach them. Nor is that a mastery rule is met: on paper
    /// such an objective is in progress, as on their page. Nor is who mastered one and why, its follow-up check, or that one needs
    /// review.</summary>
    private static IepItem OnPaper(IepItem iep)
    {
        (IepConsultationLog consultation, IepBehaviourPlan behaviours, IepFamilyRole family) =
            (iep.Sections.Consultation, iep.Sections.BehaviourPlan, iep.Sections.FamilyRole);
        return iep with
        {
            AcademicServices = [.. iep.AcademicServices.Select(GoalOf)],
            SkillServices = [.. iep.SkillServices.Select(GoalOf)],
            Services = iep.Services with { SuggestedSupportServices = [], ResponsibleWithoutService = [] },
            Accommodations = iep.Accommodations with { Suggested = [] },
            Reviews = new IepReviews([], CanRecord: false),
            Sections = iep.Sections with
            {
                BehaviourPlan = behaviours with
                {
                    Entries = [.. behaviours.Entries.Select(b => b.Objective is { } o ? b with { Objective = o with { Status = StatusOf(o.Status) } } : b)],
                },
                FamilyRole = family with
                {
                    Practices = [.. family.Practices.Select(p => p with { Objective = p.Objective with { Status = StatusOf(p.Objective.Status) } })],
                },
                Consultation = consultation with { Section = consultation.Section with { IsShown = false, HasEntry = false }, Entries = [] },
            },
        };

        static IepGoalItem GoalOf(IepGoalItem goal) => goal with
        {
            Objectives =
            [
                .. goal.Objectives.Where(o => !o.IsPending)
                    .Select(o => o with
                    {
                        Status = StatusOf(o.Status), Mastery = null, Progress = o.Progress is { } p ? p with { HasResults = p.Latest is not null } : null,
                        ReviewFlags = [],
                    }),
            ],
            PointsWithoutObjective = [.. goal.PointsWithoutObjective, .. goal.Objectives.Where(o => o.IsPending).SelectMany(o => o.Points)],
        };

        static string? StatusOf(string? status) => status == nameof(IepObjectiveStatus.RuleMet) ? nameof(IepObjectiveStatus.InProgress) : status;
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
