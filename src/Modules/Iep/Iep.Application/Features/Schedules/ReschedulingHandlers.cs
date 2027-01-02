using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Education.Contracts;
using FluentValidation;
using Iep.Application.Features.Ieps;
using Iep.Contracts.Ieps;
using Iep.Contracts.Schedules;
using Iep.Domain;
using Iep.Domain.Sessions;
using SharedKernel;

namespace Iep.Application.Features.Schedules;

internal sealed class ListSessionsToRescheduleHandler(ReschedulingReads sessions, IepReads ieps)
    : IQueryHandler<ListSessionsToRescheduleQuery, IReadOnlyList<ReschedulingItem>>
{
    public async Task<Result<IReadOnlyList<ReschedulingItem>>> HandleAsync(ListSessionsToRescheduleQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<SessionToReschedule> waiting = await sessions.InAsync(query.BranchId, ct);
        IReadOnlyDictionary<Guid, IepPerson> people = await ieps.PeopleAsync(waiting.Select(w => w.Session.HolderId).Distinct(), ct);
        return Result.Success<IReadOnlyList<ReschedulingItem>>(
        [
            .. waiting.Select(w => new ReschedulingItem(
                w.Session.Id, w.Iep.Id, IepReads.StudentOf(w.Student), IepReads.Entry(w.Service.Entry), w.Session.PlannedDate!.Value, w.Session.Priority.ToString(),
                w.Session.Minutes, people[w.Session.HolderId], [.. w.Causes.Select(c => new ReschedulingReasonItem(c.Reason.ToString(), c.DayOffNameAr, c.DayOffNameEn))],
                w.WaitingSince, w.Session.Version)),
        ]);
    }
}

internal sealed class GetReschedulingChoiceValidator : AbstractValidator<GetReschedulingChoiceQuery>
{
    public GetReschedulingChoiceValidator() => RuleFor(q => q.Week).IsInTheCalendar();
}

/// <summary>One that was decided meanwhile is no longer there. What is offered goes by the same rules as what is asked then.</summary>
internal sealed class GetReschedulingChoiceHandler(
    ReschedulingReads sessions, PlannedWeekReads weeks, ScheduledSessionReads scheduled, PlanningChecks checks, IBranchCalendar calendar, CareTeamReads careTeams,
    IepReads ieps) : IQueryHandler<GetReschedulingChoiceQuery, ReschedulingChoice>
{
    public async Task<Result<ReschedulingChoice>> HandleAsync(GetReschedulingChoiceQuery query, CancellationToken ct = default)
    {
        if (await sessions.FindAsync(query.BranchId, query.SessionId, ct) is not { } waiting)
        {
            return IepErrors.ScheduleSessionNotFound;
        }

        IReadOnlySet<Guid> careTeam = await careTeams.WithAccessAsync(waiting.Student, ct);
        if (query.HolderId is { } asked && !careTeam.Contains(asked))
        {
            return IepErrors.SubstituteNotOnCareTeam;
        }

        Session session = waiting.Session;
        PlannedWeek week = await weeks.OfAsync(query.BranchId, query.Week ?? session.PlannedDate!.Value, ct);
        IEnumerable<IepPerson> team = (await ieps.PeopleAsync(careTeam, ct)).Values.OrderBy(p => p.FullName, PersonSort.Names).ThenBy(p => p.Id);

        // With another day it goes to the provider that the service has now, unless a substitute holds it. One who lost their access does not hold it on any day.
        (Guid stays, Guid provider) = (session.HolderOn(null, waiting.Service), waiting.Service.ProviderId);
        IepPerson[] holders = careTeam.Contains(stays) ? [] : [.. team.OrderBy(p => p.Id != provider)];
        Guid? holder = query.HolderId ?? (holders.Length == 0 ? stays : careTeam.Contains(provider) ? provider : null);
        (DateOnly? suggested, IReadOnlyList<ClassScheduleDayChoice> days) = holder is { } who ? await DaysAsync(query.BranchId, week, waiting, who, ct) : (null, []);
        return new ReschedulingChoice(
            session.Id, await TeachersAsync(query.BranchId, week.Today, waiting, [.. team], ct), week.Week.First, week.Week.Last, holders, holder, suggested, days);
    }

    private async Task<(DateOnly? Suggested, IReadOnlyList<ClassScheduleDayChoice> Days)> DaysAsync(
        Guid branchId, PlannedWeek week, SessionToReschedule waiting, Guid holderId, CancellationToken ct)
    {
        Session session = waiting.Session;
        SessionToPlan wanted = new(session.Id, holderId, waiting.Student.Id, session.Minutes, waiting.Iep.LastSessionDay);
        PlanningDays planning = await checks.OfAsync(branchId, week.Today, week.Week.Days, week.Sessions, [holderId], ct);
        DateOnly[] withService = [.. week.Sessions.Where(s => s.Service.Id == waiting.Service.Id).Select(s => s.Day)];
        return (planning.SuggestedDay(wanted, waiting.Service, withService, session.RoomId),
        [
            .. week.Week.Days.Where(d => d.Date >= week.Week.First).Select(d => new ClassScheduleDayChoice(
                d.Date, GetClassScheduleDaysHandler.ShownOf(planning.RefusalOf(wanted, d.Date, session.RoomId), d), planning.FullRooms(wanted, d.Date))),
        ]);
    }

    /// <param name="careTeam">By name.</param>
    private async Task<IReadOnlyList<ReschedulingTeacher>> TeachersAsync(
        Guid branchId, DateOnly today, SessionToReschedule waiting, IepPerson[] careTeam, CancellationToken ct)
    {
        if (waiting.Has(ReschedulingReason.DayOff) || waiting.Has(ReschedulingReason.AfterEnd))
        {
            return [];
        }

        Session session = waiting.Session;
        DateOnly day = session.PlannedDate!.Value;
        IepPerson[] others = [.. careTeam.Where(p => p.Id != session.HolderId)];
        IReadOnlyList<BranchCalendarDay> days = await calendar.GetDaysAsync(branchId, day, day, ct);
        PlanningDays planning = await checks.OfAsync(branchId, today, days, await scheduled.InAsync(branchId, day, day, ct), others.Select(o => o.Id), ct);
        return
        [
            .. others.Select(p => new ReschedulingTeacher(
                    p, p.Id == session.ProviderId, GetClassScheduleDaysHandler.ShownOf(
                        planning.RefusalOfHolder(new SessionToPlan(session.Id, p.Id, waiting.Student.Id, session.Minutes, null), day), days[0])))
                .OrderBy(t => !t.IsProvider || t.Refusal is not null),
        ];
    }
}
