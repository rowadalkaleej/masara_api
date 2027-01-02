using BuildingBlocks.Definitions;
using BuildingBlocks.Pagination;
using Catalog.Contracts;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.Offer;
using Diagnosis.Contracts.CareTeam;
using Diagnosis.Contracts.EducationalDiagnoses;
using Education.Contracts.Teaching;
using Identity.Contracts.Users;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>An IEP as the API shows it.</summary>
internal sealed class IepReads(
    IepDbContext db, IUserDirectory users, ICareTeamDirectory careTeams, CareTeamReads careTeamReads, ITeacherDirectory teachers, ICatalogBasisDirectory basis,
    IRequiredSpecializationDirectory specializations, ISkillItemDirectory skillItems, IepServiceReads services, IepSupportReads support, IepSectionReads sections,
    IepReviewReads reviews, IepEndReads ends, NextStepReads next, IepStepReads steps, CarryOverReads carryOver, ProgressReads progress,
    ReviewFlagReads flags, BranchDateReads dates)
{
    /// <summary>What the parts of an IEP are shown with.</summary>
    /// <param name="Linked">The skill items of the points without an objective to which the catalog links one.</param>
    /// <param name="Progress">Of each objective; null on a Draft, where nothing has begun.</param>
    /// <param name="Flags">The open ones by objective.</param>
    /// <param name="Clock">Of the branch of the student.</param>
    private sealed record Shown(
        IndividualPlan Iep, StudentIepRights Access, IReadOnlyDictionary<Guid, IepPerson> People, IReadOnlySet<Guid> Linked,
        IReadOnlyDictionary<Guid, ObjectiveProgress>? Progress, ILookup<Guid, ReviewFlag> Flags, BranchClock Clock)
    {
        public ProgressAverage? AverageOf(IEnumerable<IepObjective> objectives) => Progress is { } all ? ProgressReads.AverageOf(objectives, all) : null;
    }

    /// <param name="access">The caller's, to the student of the IEP.</param>
    public async Task<IepItem> ItemAsync(Guid id, StudentIepRights access, CancellationToken ct)
    {
        IndividualPlan iep = await db.Ieps.AsNoTracking().Include(i => i.Objectives).ThenInclude(o => o.Sources).WithParts().SingleAsync(i => i.Id == id, ct);
        StudentSummary student = access.Student!;
        Guid[] members = [.. (await careTeams.GetMembersAsync([student.Id], ct)).Select(m => m.UserId)];
        ILookup<Guid, ReviewFlag> open = await flags.OpenOfAsync(iep, ct);
        IReadOnlyDictionary<Guid, IepPerson> people = await PeopleAsync(
            [
                .. members, .. iep.Points.Select(p => p.AuthorId), .. open.SelectMany(f => f).Select(f => f.AnsweredBy).OfType<Guid>(),
                .. iep.Objectives.SelectMany(o => new[] { o.ResponsibleId, o.StoppedBy, o.MasteredBy, o.AuthorId, o.DecidedBy }).Append(iep.GuardianViewBy).Append(iep.EndedBy)
                    .OfType<Guid>(),
            ], ct);
        Guid[] waiting = [.. iep.Points.Where(p => p.ObjectiveId is null).Select(p => p.SkillItemId)];
        Shown shown = new(
            iep, access, people, (await skillItems.GetObjectivesAsync(waiting, ct)).Where(i => i.Value.Count > 0).Select(i => i.Key).ToHashSet(),
            iep.Status == IepStatus.Draft ? null : await progress.OfAsync(iep.Objectives, ct), open, await dates.ClockAsync(student, ct));
        (IReadOnlyList<IepCareTeamMember> careTeam, IReadOnlyList<IepRequiredSpecialization> required) = await CareTeamAsync(iep, student, members, people, ct);

        ILookup<bool, IepGoalItem> goals = iep.ShownGoals().ToLookup(g => g.DomainCode == CatalogDefinitions.AcademicDomainCode, g => GoalOf(shown, g));
        bool canEdit = access.Right == IepRight.Change && iep.IsOpen;
        bool canEditActive = canEdit && iep.Status == IepStatus.Active;
        IepSupportParts parts = await support.ItemAsync(iep, access, ct);
        List<IndividualPlan> all = await steps.AllOfAsync(student.Id, ct);
        IndividualPlan? earlier = all.SingleOrDefault(i => i.Id == iep.PreparedFromId);
        IepSteps can = (await steps.OfAsync(access, all, ct))[iep.Id];
        return new IepItem(
            iep.Id, StudentOf(student), iep.Status.ToString(), iep.EducationalDiagnosisId,
            iep.CreatedAt, iep.ActivateBy, iep.StartDate, iep.EndDate, iep.AgeInMonths, AgeRangeOf(iep), Entry(iep.Template), iep.SetUpAt,
            SettingsOf(iep), [.. goals[true]], [.. goals[false]],
            [.. iep.PresentLevels.OrderBy(l => l.DomainCode, StringComparer.Ordinal).Select(l =>
                new IepPresentLevelItem(l.Id, Entry(l.Domain), new IepText(l.StrengthsAr, l.StrengthsEn), new IepText(l.NeedsAr, l.NeedsEn)))],
            iep.FamilyPriorities, iep.StudentViews, careTeam, required, await services.ItemAsync(iep, access, ct),
            parts.Accommodations, IepSupportReads.PlacementOf(iep), parts.SessionForms, parts.Timetable, parts.EarlierTimetables,
            await sections.ItemAsync(iep, access, ct), parts.TeamMeeting,
            await reviews.ItemAsync(iep, access, ct),
            iep.GuardianView is { } view
                ? new IepGuardianView(
                    view, people[iep.GuardianViewBy!.Value], iep.GuardianViewAt!.Value, access.Right == IepRight.Change,
                    iep.Status == IepStatus.Cancelled ? iep.IsCancelledShown : null)
                : null,
            canEdit, CanSwitchTemplate: canEdit && iep.Status == IepStatus.Draft, CanActivate: canEdit && iep.Status == IepStatus.Draft,
            access.MayAddObjective && iep.IsOpen, await ends.EndingAsync(iep, student, ct),
            iep.EndedHow is { } how ? new IepEndItem(how.ToString(), iep.EndedAt!.Value, iep.EndedBy is { } endedBy ? people[endedBy] : null, iep.CancelReason) : null,
            CanChangeEndDate: canEditActive, CanComplete: canEditActive, CanCancel: canEdit, CanPrint: access.Right == IepRight.Change,
            CanStartReDiagnosis: access.Right == IepRight.Change && await next.CanStartReDiagnosisAsync(student, ct),
            earlier is null ? null : PreparedFromOf(earlier), await carryOver.OfAsync(iep, earlier, access, ct),
            can.CanPrepareNext, can.CanReopen, can.CanDelete, shown.AverageOf(iep.Objectives) is { } average ? ProgressReads.ItemOf(average) : null, iep.Version);
    }

    public static IepPreparedFrom PreparedFromOf(IndividualPlan earlier) => new(earlier.Id, earlier.Status.ToString(), earlier.StartDate, earlier.EndDate);

    /// <summary>Those that are worked on first, by priority.</summary>
    public static IEnumerable<IepObjective> InOrder(IEnumerable<IepObjective> objectives) =>
        objectives.OrderBy(o => o.IsReadOnly).ThenBy(o => o.Priority ?? int.MaxValue).ThenBy(o => o.PerformanceEn, StringComparer.Ordinal).ThenBy(o => o.Id);

    /// <summary>It says nothing on a Draft, nor of a Pending objective.</summary>
    public static string? StatusOf(IndividualPlan iep, IepObjective o) => iep.Status == IepStatus.Draft || o.IsPending ? null : o.Status.ToString();

    public static IepStudent StudentOf(StudentSummary student) => new(student.Id, student.StudentNumber, student.FullNameAr, student.FullNameEn);

    public static IepSummary SummaryOf(IndividualPlan iep, bool canMakeNewDraft, IepSteps can) => new(
        iep.Id, iep.Status.ToString(), iep.CreatedAt, iep.ActivateBy, iep.StartDate, iep.EndDate, AgeRangeOf(iep), Entry(iep.Template), canMakeNewDraft,
        iep.PreparedFromId, can.CanPrepareNext, can.CanReopen, can.CanDelete);

    public async Task<IReadOnlyDictionary<Guid, IepPerson>> PeopleAsync(IEnumerable<Guid> ids, CancellationToken ct) =>
        (await users.GetManyAsync(ids.Distinct(), ct)).ToDictionary(u => u.Id, u => new IepPerson(u.Id, u.FullName, u.FullNameEn));

    /// <summary>People as the history shows them.</summary>
    public async Task<IReadOnlyDictionary<Guid, IepValue>> NamesAsync(IEnumerable<Guid> ids, CancellationToken ct) =>
        (await PeopleAsync(ids, ct)).ToDictionary(p => p.Key, p => new IepValue(null, p.Value.FullName, p.Value.FullNameEn ?? p.Value.FullName));

    public async Task<IepValue> NameAsync(Guid id, CancellationToken ct) => (await NamesAsync([id], ct))[id];

    /// <summary>The care team now, and every specialization that what counts for the student requires. By the rules of the care team
    /// in Diagnosis: a member without access covers nothing, and nobody is outside while nothing is required.</summary>
    private async Task<(IReadOnlyList<IepCareTeamMember> Members, IReadOnlyList<IepRequiredSpecialization> Required)> CareTeamAsync(
        IndividualPlan iep, StudentSummary student, IReadOnlyCollection<Guid> members, IReadOnlyDictionary<Guid, IepPerson> people, CancellationToken ct)
    {
        EntryName[] required = await RequiredAsync(student.Id, ct);
        var withAccess = (await users.GetTeachersAndSpecialistsAsync([student.BranchId], members, ct)).Select(w => w.UserId).ToHashSet();
        ILookup<Guid, Guid> held = (await teachers.GetSpecializationsAsync(members, ct))
            .SelectMany(t => t.SpecializationIds, (t, id) => (t.UserId, Id: id)).ToLookup(t => t.UserId, t => t.Id);
        ILookup<Guid?, IepObjective> responsible = iep.Objectives.Where(o => !o.IsReadOnly).ToLookup(o => o.ResponsibleId);
        return (
            [
                .. members.Select(m => new IepCareTeamMember(
                        people[m], withAccess.Contains(m), required.Length > 0 && !required.Any(r => held[m].Contains(r.Id)), responsible[m].Count()))
                    .OrderBy(m => m.User.FullName, PersonSort.Names).ThenBy(m => m.User.Id),
            ],
            [.. required.Select(r => new IepRequiredSpecialization(new IepEntry(r.Id, r.Code, r.NameAr, r.NameEn), withAccess.Any(m => held[m].Contains(r.Id))))]);
    }

    /// <summary>The required specializations that no care team member with access holds.</summary>
    public async Task<IReadOnlyList<EntryName>> UncoveredSpecializationsAsync(StudentSummary student, CancellationToken ct)
    {
        EntryName[] required = await RequiredAsync(student.Id, ct);
        if (required.Length == 0)
        {
            return [];
        }

        var held = (await teachers.GetSpecializationsAsync([.. await careTeamReads.WithAccessAsync(student, ct)], ct)).SelectMany(t => t.SpecializationIds).ToHashSet();
        return [.. required.Where(r => !held.Contains(r.Id))];
    }

    /// <summary>What the diagnoses and the category that count for the student require, by code.</summary>
    private async Task<EntryName[]> RequiredAsync(Guid studentId, CancellationToken ct)
    {
        CatalogBasis counting = (await basis.GetAsync([studentId], ct))[studentId];
        Guid[] medicalIds = [.. counting.DiagnosisIds, .. new[] { counting.CategoryId }.OfType<Guid>()];
        return medicalIds.Length == 0 ? [] :
        [
            .. (await specializations.GetManyAsync(medicalIds, ct)).Values.SelectMany(s => s).DistinctBy(s => s.Id).OrderBy(s => s.Code, StringComparer.Ordinal),
        ];
    }

    private static IepGoalItem GoalOf(Shown shown, IepGoal goal)
    {
        IepObjective[] own = [.. InOrder(shown.Iep.Objectives.Where(o => o.GoalId == goal.Id))];
        ProgressAverage? average = shown.AverageOf(own);
        return new IepGoalItem(
            goal.Id, Entry(goal.Domain), goal.Subject is { } subject ? Entry(subject) : null, [.. own.Select(o => ObjectiveOf(shown, o))],
            PointsOf(shown, p => p.GoalId == goal.Id && p.ObjectiveId is null), average is null ? null : ProgressReads.ItemOf(average),
            average is { IsMastered: true });
    }

    private static IepPointItem[] PointsOf(Shown shown, Func<IepPoint, bool> which) =>
        [.. IndividualPlan.InOrder(shown.Iep.Points.Where(which)).Select(p => PointOf(shown, p))];

    private static IepObjectiveItem ObjectiveOf(Shown shown, IepObjective o)
    {
        bool isOpen = shown.Iep.IsOpen && !o.IsReadOnly;
        bool canEdit = isOpen && shown.Access.MayEdit(o);
        bool bySupervisor = isOpen && shown.Access.Right == IepRight.Change;
        bool isMastered = o.Status == IepObjectiveStatus.Mastered;
        bool canDecideOnMastery = bySupervisor && shown.Iep.Status == IepStatus.Active && !o.IsPending;
        return new IepObjectiveItem(
            o.Id, o.CatalogObjectiveId, new IepText(o.PerformanceAr, o.PerformanceEn), new IepText(o.ConditionAr, o.ConditionEn),
            new IepText(o.CriterionAr, o.CriterionEn), StatusOf(shown.Iep, o), o.IsPending,
            o.OwnText is { } state
                ? new IepOwnText(state.ToString(), shown.People[o.AuthorId!.Value], o.SentAt!.Value, o.RejectReason, o.DecidedBy is { } by ? shown.People[by] : null, o.DecidedAt,
                    o.RejectCode?.ToString())
                : null,
            o.StoppedBy is { } stoppedBy ? new IepObjectiveStop(o.StopReason!, shown.People[stoppedBy], o.StoppedAt!.Value) : null,
            o.MasteredBy is { } masteredBy ? new IepObjectiveMastery(shown.People[masteredBy], o.MasteredAt!.Value, o.MasteryReason, CheckOf(shown, o)) : null,
            [.. o.Sources.OrderBy(s => s.DiagnosisCode, StringComparer.Ordinal).Select(s => Entry(s.Diagnosis))],
            o.MeasurementType.ToString(), TextOf(o.UnitAr, o.UnitEn), o.Direction, o.Trials, o.MinimumAttempts, o.Baseline, o.BaselineOn, o.IsBaselineCorrected,
            o.Target, new IepMasteryRule(o.MasterySessions, o.MasteryConsecutive), o.Priority,
            o.ResponsibleId is { } responsible ? shown.People[responsible] : null, o.Strategy is { } strategy ? Entry(strategy) : null,
            TextOf(o.FamilyActivityAr, o.FamilyActivityEn),
            PointsOf(shown, p => o.Status == IepObjectiveStatus.Stopped ? o.StoppedPoints.Contains(p.Id) : p.ObjectiveId == o.Id),
            canEdit, CanEditTarget: canEdit || isMastered && shown.Iep.IsOpen && shown.Access.MayEdit(o), canEdit && o.IsPending, bySupervisor, bySupervisor,
            CanStop: canDecideOnMastery, CanMaster: canDecideOnMastery,
            CanReopen: isMastered && shown.Iep.Status == IepStatus.Active && shown.Access.Right == IepRight.Change,
            canEdit && shown.Iep.MayRemove(o), bySupervisor && o.OwnText == OwnTextState.Waiting,
            shown.Progress is { } progress && !o.IsPending ? ProgressReads.ItemOf(o, progress[o.Id]) : null,
            [
                .. shown.Flags[o.Id].Select(f => new IepReviewFlag(
                    f.Id, f.Kind.ToString(), shown.Clock.DateOf(f.RaisedAt)!.Value,
                    f.AnsweredBy is { } answeredBy ? new IepReviewFlagAnswer(shown.People[answeredBy], f.AnsweredAt!.Value, f.AnswerNote) : null)),
            ]);
    }

    /// <summary>Due until a Complete session has it. That a Draft has it already is for who reads that one.</summary>
    /// <param name="o">A Mastered one.</param>
    private static IepFollowUpCheck? CheckOf(Shown shown, IepObjective o)
    {
        if (o.CheckOn is not { } checkOn)
        {
            return null;
        }

        ObjectiveProgress now = shown.Progress![o.Id];
        return new IepFollowUpCheck(
            checkOn, IsDue: now.Check is null && checkOn <= shown.Clock.Today && shown.Iep.Status == IepStatus.Active, ProgressReads.ResultOf(now.Check),
            now.Check is { IsBelowMinimum: true }, now.IsHolding);
    }

    private static IepPointItem PointOf(Shown shown, IepPoint p) => new(
        p.Id, p.SkillItemId, p.NameAr, p.NameEn, p.Type.ToString(), TextOf(p.UnitAr, p.UnitEn), p.Target, p.Direction, p.Rating, p.Value, p.IsYes, p.ScoredOn,
        p.IsStrength, p.Priority, shown.People[p.AuthorId], p.ObjectiveId is not null ? null : shown.Linked.Contains(p.SkillItemId) ? "Pick" : "Objective");

    private static IepAgeRange? AgeRangeOf(IndividualPlan iep) => iep.AgeRange is { } range
        ? new IepAgeRange(range.Entry.Id, range.Entry.Code, range.Entry.NameAr, range.Entry.NameEn, range.StartMonths, range.EndMonths, iep.IsAgeRangeChosen)
        : null;

    private static IepSettingsItem SettingsOf(IndividualPlan iep) => new(
        iep.Length, iep.LengthMonths, iep.NoticeDays, iep.GraceDays, iep.BehaviourPlan, iep.TransitionPlan, iep.FamilyRole, iep.Consultation,
        iep.SessionsWithoutImprovement, iep.DaysWithoutSession, iep.FollowUpCheckDays, new IepMasteryRule(iep.MasterySessions, iep.MasteryConsecutive),
        iep.GuardianSees, iep.SettingsChangedByHand);

    /// <summary>Null when neither language has one, such as the unit of what is no quantity.</summary>
    public static IepText? TextOf(string? ar, string? en) => ar is null && en is null ? null : new IepText(ar, en);

    public static IepEntry Entry(PickedEntry entry) => new(entry.Id, entry.Code, entry.NameAr, entry.NameEn);
}
