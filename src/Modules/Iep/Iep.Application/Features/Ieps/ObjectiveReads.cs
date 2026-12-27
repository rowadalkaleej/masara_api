using Catalog.Contracts.Checklists;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.Offer;
using Diagnosis.Contracts.CareTeam;
using Diagnosis.Contracts.EducationalDiagnoses;
using Iep.Domain.Ieps;
using Identity.Contracts.Users;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>Who can be responsible for an objective.</summary>
internal sealed class CareTeamReads(ICareTeamDirectory careTeams, IUserDirectory users)
{
    /// <summary>The care team members who work in the student's branch now: the others have no access, so they cannot be
    /// responsible.</summary>
    public async Task<IReadOnlySet<Guid>> WithAccessAsync(StudentSummary student, CancellationToken ct) =>
        (await WithAccessAsync([student], ct))[student.Id].ToHashSet();

    /// <summary>The same for each of the students, by the id of the student.</summary>
    public async Task<ILookup<Guid, Guid>> WithAccessAsync(IReadOnlyCollection<StudentSummary> students, CancellationToken ct)
    {
        var branches = students.ToDictionary(s => s.Id, s => s.BranchId);
        IReadOnlyList<CareTeamMembership> members = await careTeams.GetMembersAsync([.. branches.Keys], ct);
        var working = (await users.GetTeachersAndSpecialistsAsync(branches.Values.Distinct(), members.Select(m => m.UserId).Distinct(), ct))
            .Select(w => (w.BranchId, w.UserId)).ToHashSet();
        return members.Where(m => working.Contains((branches[m.StudentId], m.UserId))).ToLookup(m => m.StudentId, m => m.UserId);
    }
}

/// <summary>What a new objective starts with, whether it is picked or written.</summary>
internal sealed class NewObjectiveReads(CareTeamReads careTeams, ObjectiveOfferReads offers, IApprovedDiagnosisDirectory diagnoses)
{
    /// <summary>Who signed the section of a point, when they have access; else the care team member who adds it. Null when a Supervisor
    /// does.</summary>
    public async Task<Guid?> ResponsibleAsync(StudentIepRights rights, IReadOnlyList<IepPoint> covered, CancellationToken ct)
    {
        IReadOnlySet<Guid> careTeam = await careTeams.WithAccessAsync(rights.Student!, ct);
        return covered.Select(p => (Guid?)p.AuthorId).FirstOrDefault(a => careTeam.Contains(a!.Value)) ?? rights.MemberId;
    }

    /// <summary>That of the first point which came from a checklist.</summary>
    public async Task<MasteryRule?> ChecklistRuleAsync(IndividualPlan iep, IReadOnlyList<IepPoint> covered, CancellationToken ct)
    {
        if (covered.Count == 0)
        {
            return null;
        }

        ApprovedDiagnosis diagnosis = (await diagnoses.GetAsync([iep.EducationalDiagnosisId], ct)).Single();
        IReadOnlyDictionary<Guid, MasteryRule> rules = await offers.ChecklistRulesAsync(
            diagnosis.Sections.SelectMany(s => s.Items).Where(i => covered.Any(p => p.SkillItemId == i.SkillItemId)), ct);
        return covered.Select(p => rules.GetValueOrDefault(p.SkillItemId)).FirstOrDefault(r => r is not null);
    }
}

/// <summary>What the catalog says about the objectives of a student.</summary>
internal sealed class ObjectiveOfferReads(ICatalogBasisDirectory basis, IOfferDirectory offer, IChecklistDirectory checklists)
{
    /// <summary>Every objective that counts for the student, whatever its age.</summary>
    /// <param name="skillItems">Those of the points: the approved diagnosis brought them, also when they are in no standard set and
    /// linked to no diagnosis.</param>
    public async Task<IReadOnlyList<OfferedObjective>> OfAsync(Guid studentId, IReadOnlyCollection<Guid> skillItems, CancellationToken ct)
    {
        CatalogBasis counting = (await basis.GetAsync([studentId], ct))[studentId];
        return await offer.GetObjectivesAsync(counting.DiagnosisIds, counting.CategoryId, skillItems, ct);
    }

    /// <summary>By skill item, the mastery rule of the checklist it came from, in the version the diagnosis used. An item of no
    /// checklist is absent.</summary>
    public async Task<IReadOnlyDictionary<Guid, MasteryRule>> ChecklistRulesAsync(IEnumerable<ApprovedItem> items, CancellationToken ct)
    {
        var used = items.Where(i => i.Checklist is not null).ToDictionary(i => i.SkillItemId, i => i.Checklist!);
        if (used.Count == 0)
        {
            return new Dictionary<Guid, MasteryRule>();
        }

        var rules = (await checklists.GetVersionsAsync(used.Values.Distinct().ToDictionary(c => c.Id, c => c.VersionNumber), ct))
            .ToDictionary(v => v.ChecklistId, v => new MasteryRule(v.MasteryRule.Sessions, v.MasteryRule.Consecutive));
        return used.ToDictionary(u => u.Key, u => rules[u.Value.Id]);
    }

    /// <summary>The objective as it goes on an IEP.</summary>
    /// <param name="checklistRule">For one without a mastery rule of its own; null when no checklist gives one.</param>
    /// <param name="defaultRule">Of the IEP, for one without either.</param>
    public static PickedObjective Picked(OfferedObjective offered, MasteryRule? checklistRule, MasteryRule defaultRule)
    {
        SkillItemObjective o = offered.Objective;
        MasteryRule? own = o.MasteryRule ?? checklistRule;
        MasteryRule rule = own ?? defaultRule;
        return new PickedObjective(
            o.Id, new ObjectiveWords(Text(o.Performance), Text(o.Condition), Text(o.Criterion)), Enum.Parse<MeasurementType>(o.MeasurementType), o.Target,
            offered.Quantity is { } quantity ? new QuantityUnit(Text(quantity.Unit), quantity.Direction) : null, offered.Quantity?.Target,
            rule.Sessions, rule.Consecutive, own is null, o.SuggestedStrategy is { } strategy ? Entry(strategy) : null,
            o.SuggestedFamilyActivity is { } activity ? Text(activity) : null, [.. offered.SourceDiagnoses.Select(Entry)]);
    }

    /// <summary>The entries of the catalog that an IEP with this objective stores.</summary>
    public static IEnumerable<Guid> IdsOf(OfferedObjective offered) =>
    [
        offered.Objective.Id, offered.Objective.Goal.Domain.Id, .. offered.SourceDiagnoses.Select(d => d.Id),
        .. offered.Objective.SuggestedStrategy is { } strategy ? [strategy.Id] : Array.Empty<Guid>(),
    ];

    public static PickedEntry Entry(EntryName name) => new(name.Id, name.Code, name.NameAr, name.NameEn);

    public static BilingualText Text(LocalizedText text) => new(text.Ar, text.En);
}
