using BuildingBlocks.Definitions;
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
    IepDbContext db, IUserDirectory users, ICareTeamDirectory careTeams, ITeacherDirectory teachers, ICatalogBasisDirectory basis,
    IRequiredSpecializationDirectory specializations, IepServiceReads services)
{
    /// <param name="access">The caller's, to the student of the IEP.</param>
    public async Task<IepItem> ItemAsync(Guid id, StudentIepRights access, CancellationToken ct)
    {
        IndividualPlan iep = await db.Ieps.AsNoTracking().Include(i => i.Goals).Include(i => i.Points).Include(i => i.Objectives).Include(i => i.PresentLevels)
            .AsSplitQuery().SingleAsync(i => i.Id == id, ct);
        StudentSummary student = access.Student!;
        Guid[] members = [.. (await careTeams.GetMembersAsync([student.Id], ct)).Select(m => m.UserId)];
        IReadOnlyDictionary<Guid, IepPerson> people = await PeopleAsync(
            [.. members, .. iep.Points.Select(p => p.AuthorId), .. iep.Objectives.Select(o => o.ResponsibleId).OfType<Guid>()], ct);
        (IReadOnlyList<IepCareTeamMember> careTeam, IReadOnlyList<IepRequiredSpecialization> required) = await CareTeamAsync(iep, student, members, people, ct);
        ILookup<bool, IepGoalItem> goals = iep.Goals.OrderBy(g => g.DomainCode, StringComparer.Ordinal).ThenBy(g => g.SubjectId is null)
            .ThenBy(g => g.SubjectCode, StringComparer.Ordinal).ToLookup(g => g.DomainCode == CatalogDefinitions.AcademicDomainCode, g => GoalOf(iep, g, people));
        bool canEdit = access.Right == IepRight.Change && iep.IsOpen;
        return new IepItem(
            iep.Id, new IepStudent(student.Id, student.StudentNumber, student.FullNameAr, student.FullNameEn), iep.Status.ToString(), iep.EducationalDiagnosisId,
            iep.CreatedAt, iep.ActivateBy, iep.AgeInMonths, AgeRangeOf(iep), Entry(iep.Template), iep.SetUpAt, SettingsOf(iep), [.. goals[true]], [.. goals[false]],
            [.. iep.PresentLevels.OrderBy(l => l.DomainCode, StringComparer.Ordinal).Select(l =>
                new IepPresentLevelItem(l.Id, Entry(l.Domain), new IepText(l.StrengthsAr, l.StrengthsEn), new IepText(l.NeedsAr, l.NeedsEn)))],
            iep.FamilyPriorities, iep.StudentViews, careTeam, required, await services.ItemAsync(iep, access, ct), canEdit,
            canEdit && iep.Status == IepStatus.Draft, iep.Version);
    }

    public static IepSummary SummaryOf(IndividualPlan iep) =>
        new(iep.Id, iep.Status.ToString(), iep.CreatedAt, iep.ActivateBy, AgeRangeOf(iep), Entry(iep.Template));

    public async Task<IReadOnlyDictionary<Guid, IepPerson>> PeopleAsync(IEnumerable<Guid> ids, CancellationToken ct) =>
        (await users.GetManyAsync(ids.Distinct(), ct)).ToDictionary(u => u.Id, u => new IepPerson(u.Id, u.FullName, u.FullNameEn));

    /// <summary>The care team now, and every specialization that what counts for the student requires. By the rules of the care team
    /// in Diagnosis: a member without access covers nothing, and nobody is outside while nothing is required.</summary>
    private async Task<(IReadOnlyList<IepCareTeamMember> Members, IReadOnlyList<IepRequiredSpecialization> Required)> CareTeamAsync(
        IndividualPlan iep, StudentSummary student, IReadOnlyCollection<Guid> members, IReadOnlyDictionary<Guid, IepPerson> people, CancellationToken ct)
    {
        CatalogBasis counting = (await basis.GetAsync([student.Id], ct))[student.Id];
        Guid[] medicalIds = [.. counting.DiagnosisIds, .. new[] { counting.CategoryId }.OfType<Guid>()];
        EntryName[] required = medicalIds.Length == 0 ? [] :
        [
            .. (await specializations.GetManyAsync(medicalIds, ct)).Values.SelectMany(s => s).DistinctBy(s => s.Id).OrderBy(s => s.Code, StringComparer.Ordinal),
        ];
        var withAccess = (await users.GetTeachersAndSpecialistsAsync([student.BranchId], members, ct)).Select(w => w.UserId).ToHashSet();
        ILookup<Guid, Guid> held = (await teachers.GetSpecializationsAsync(members, ct))
            .SelectMany(t => t.SpecializationIds, (t, id) => (t.UserId, Id: id)).ToLookup(t => t.UserId, t => t.Id);
        ILookup<Guid?, IepObjective> responsible = iep.Objectives.ToLookup(o => o.ResponsibleId);
        return (
            [
                .. members.Select(m => new IepCareTeamMember(
                        people[m], withAccess.Contains(m), required.Length > 0 && !required.Any(r => held[m].Contains(r.Id)), responsible[m].Count()))
                    .OrderBy(m => m.User.FullName, StringComparer.Ordinal).ThenBy(m => m.User.Id),
            ],
            [.. required.Select(r => new IepRequiredSpecialization(new IepEntry(r.Id, r.Code, r.NameAr, r.NameEn), withAccess.Any(m => held[m].Contains(r.Id))))]);
    }

    private static IepGoalItem GoalOf(IndividualPlan iep, IepGoal goal, IReadOnlyDictionary<Guid, IepPerson> people)
    {
        return new IepGoalItem(
            goal.Id, Entry(goal.Domain), goal.Subject is { } subject ? Entry(subject) : null,
            [
                .. iep.Objectives.Where(o => o.GoalId == goal.Id).OrderBy(o => o.Priority ?? int.MaxValue).ThenBy(o => o.PerformanceEn, StringComparer.Ordinal)
                    .Select(o => ObjectiveOf(o, PointsOf(p => p.ObjectiveId == o.Id), people)),
            ],
            PointsOf(p => p.GoalId == goal.Id && p.ObjectiveId is null));

        IepPointItem[] PointsOf(Func<IepPoint, bool> which) =>
            [.. iep.Points.Where(which).OrderBy(p => p.Priority ?? int.MaxValue).ThenBy(p => p.NameEn, StringComparer.Ordinal).Select(p => PointOf(p, people))];
    }

    private static IepObjectiveItem ObjectiveOf(IepObjective o, IReadOnlyList<IepPointItem> points, IReadOnlyDictionary<Guid, IepPerson> people) => new(
        o.Id, o.CatalogObjectiveId, new IepText(o.PerformanceAr, o.PerformanceEn), new IepText(o.ConditionAr, o.ConditionEn),
        new IepText(o.CriterionAr, o.CriterionEn), o.MeasurementType.ToString(), TextOf(o.UnitAr, o.UnitEn), o.Direction, o.Baseline, o.BaselineOn, o.Target,
        new IepMasteryRule(o.MasterySessions, o.MasteryConsecutive), o.Priority, o.ResponsibleId is { } responsible ? people[responsible] : null,
        o.Strategy is { } strategy ? Entry(strategy) : null, TextOf(o.FamilyActivityAr, o.FamilyActivityEn), points);

    private static IepPointItem PointOf(IepPoint p, IReadOnlyDictionary<Guid, IepPerson> people) => new(
        p.Id, p.SkillItemId, p.NameAr, p.NameEn, p.Type.ToString(), TextOf(p.UnitAr, p.UnitEn), p.Target, p.Direction, p.Rating, p.Value, p.IsYes, p.ScoredOn,
        p.IsStrength, p.Priority, people[p.AuthorId]);

    private static IepAgeRange? AgeRangeOf(IndividualPlan iep) => iep.AgeRange is { } range
        ? new IepAgeRange(range.Entry.Id, range.Entry.Code, range.Entry.NameAr, range.Entry.NameEn, range.StartMonths, range.EndMonths, iep.IsAgeRangeChosen)
        : null;

    private static IepSettingsItem SettingsOf(IndividualPlan iep) => new(
        iep.Length, iep.LengthMonths, iep.NoticeDays, iep.GraceDays, iep.BehaviourPlan, iep.TransitionPlan, iep.FamilyRole, iep.Consultation,
        iep.SessionsWithoutImprovement, iep.DaysWithoutSession, iep.FollowUpCheckDays, new IepMasteryRule(iep.MasterySessions, iep.MasteryConsecutive),
        iep.GuardianSees, iep.SettingsChangedByHand);

    private static IepText? TextOf(string? ar, string? en) => ar is null && en is null ? null : new IepText(ar, en);

    public static IepEntry Entry(PickedEntry entry) => new(entry.Id, entry.Code, entry.NameAr, entry.NameEn);
}
