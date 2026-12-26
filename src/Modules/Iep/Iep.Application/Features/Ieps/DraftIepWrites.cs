using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.AgeRanges;
using Catalog.Contracts.Checklists;
using Catalog.Contracts.IepTemplates;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.Offer;
using Diagnosis.Contracts.CareTeam;
using Diagnosis.Contracts.EducationalDiagnoses;
using Iep.Domain.Ieps;
using Identity.Contracts.Users;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>
/// Fills a Draft IEP: the points and the present level from the diagnosis, the shape and the settings from the IEP template of
/// the student's age, and an objective where the catalog links exactly one to a point. It never picks among several and never
/// writes one.
/// </summary>
internal sealed class DraftIepWrites(
    IStudentDirectory students, ICareTeamDirectory careTeams, IUserDirectory users, IIepTemplateDirectory templates, ISkillItemDirectory skillItems,
    IChecklistDirectory checklists, IPickedEntryDirectory picked, IDefinitionDirectory definitions, BranchDateReads dates)
{
    private const string AddToIep = "AddToIep";

    /// <summary>An item the diagnosis decided to add, with the section it is in.</summary>
    private sealed record Added(ApprovedItem Item, Guid AuthorId);

    /// <summary>What the catalog says now about the student's age and the items.</summary>
    private sealed record CatalogContent(
        StartingIepTemplate Starting, IReadOnlyDictionary<Guid, SkillItemPlace> Places, IReadOnlyDictionary<Guid, IReadOnlyList<SkillItemObjective>> Objectives)
    {
        /// <summary>The one linked objective of the item; null when there are several or none.</summary>
        public SkillItemObjective? OnlyObjectiveOf(Guid skillItem) => Objectives[skillItem] is [var only] ? only : null;

        /// <summary>The entries that the IEP may store.</summary>
        public HashSet<Guid> Ids()
        {
            SkillItemObjective[] single = [.. Objectives.Keys.Select(OnlyObjectiveOf).OfType<SkillItemObjective>()];
            Guid?[] ids =
            [
                Starting.Template.Id, Starting.AgeRange?.Id, .. Places.Values.Select(p => (Guid?)p.Domain.Id), .. Objectives.Keys.Select(id => (Guid?)id),
                .. single.Select(o => (Guid?)o.Id), .. single.Select(o => o.SuggestedStrategy?.Id),
            ];
            return [.. ids.OfType<Guid>()];
        }
    }

    public async Task<IndividualPlan> WriteAsync(ApprovedDiagnosis diagnosis, Guid by, DateTimeOffset now, CancellationToken ct)
    {
        StudentSummary student = (await students.GetAsync([diagnosis.StudentId], ct)).Single();
        TimeZoneInfo zone = await dates.ZoneAsync(student.BranchId, ct);
        int age = StudentAge.InMonths(student.DateOfBirth, BranchDateReads.DateIn(zone, now));

        // By priority, so that the first point of an objective is the most important one.
        Added[] added =
        [
            .. diagnosis.Sections.SelectMany(s => s.Items.Where(i => i.Decision == AddToIep).Select(i => new Added(i, s.AuthorId)))
                .OrderBy(a => a.Item.Priority ?? int.MaxValue),
        ];
        CatalogContent catalog = await KeepAsync(age, diagnosis, added, ct);

        var iep = IndividualPlan.Draft(
            diagnosis.StudentId, diagnosis.Id, BranchDateReads.DateIn(zone, diagnosis.ApprovedAt), age, AgeRangeOf(catalog.Starting.AgeRange),
            TemplateOf(catalog.Starting.Template), by, now);
        await AddPointsAsync(iep, added, catalog, zone, ct);
        await AddObjectivesAsync(iep, added, catalog, student, ct);
        AddPresentLevels(iep, diagnosis, catalog.Places);
        return iep;
    }

    /// <summary>Reads what the IEP takes from the catalog, once none of it can be deleted until the IEP is saved. When an entry was
    /// deleted just before, it reads again: the deleted one is then gone from the answer.</summary>
    private async Task<CatalogContent> KeepAsync(int age, ApprovedDiagnosis diagnosis, IReadOnlyList<Added> added, CancellationToken ct)
    {
        Guid[] all = [.. diagnosis.Sections.SelectMany(s => s.Items).Select(i => i.SkillItemId).Distinct()];
        Guid[] toAdd = [.. added.Select(a => a.Item.SkillItemId)];
        while (true)
        {
            CatalogContent content = new(
                (await templates.GetStartingAsync([age], ct))[age], await skillItems.GetPlacesAsync(all, ct), await skillItems.GetObjectivesAsync(toAdd, ct));
            HashSet<Guid> ids = content.Ids();
            if ((await picked.KeepAsync(ids, ct)).Count == ids.Count)
            {
                return content;
            }
        }
    }

    private async Task AddPointsAsync(IndividualPlan iep, IReadOnlyList<Added> added, CatalogContent catalog, TimeZoneInfo zone, CancellationToken ct)
    {
        var subjectIds = added.ToDictionary(a => a.Item.SkillItemId, a => SubjectOf(a.Item.SkillItemId, catalog));
        var subjects = (await definitions.GetManyAsync(subjectIds.Values.OfType<Guid>(), ct))
            .ToDictionary(d => d.Id, d => new PickedEntry(d.Id, d.Code, d.NameAr, d.NameEn));
        foreach ((ApprovedItem item, Guid authorId) in added)
        {
            PickedEntry? subject = subjectIds[item.SkillItemId] is { } id ? subjects.GetValueOrDefault(id) : null;
            iep.AddPoint(iep.GoalOf(Entry(catalog.Places[item.SkillItemId].Domain), subject), new AssessedItem(
                item.SkillItemId, item.NameAr, item.NameEn, Enum.Parse<PointType>(item.Type), item.Unit is { } unit ? new BilingualText(unit.Ar, unit.En) : null,
                item.Target, item.Direction, item.Rating, item.Value, item.Answer switch { "Yes" => true, "No" => false, _ => null },
                item.ScoredAt is { } scoredAt ? BranchDateReads.DateIn(zone, scoredAt) : null, item.IsStrength, item.Priority, authorId));
        }
    }

    /// <summary>The subject of an item of the Academic domain: that of the goals of its linked objectives when they all name one,
    /// else that of the goals of its skill area when they name one.</summary>
    private static Guid? SubjectOf(Guid skillItem, CatalogContent catalog)
    {
        SkillItemPlace place = catalog.Places[skillItem];
        if (place.Domain.Code != CatalogDefinitions.AcademicDomainCode)
        {
            return null;
        }

        Guid?[] linked = [.. catalog.Objectives[skillItem].Select(o => o.Goal.SubjectId).Distinct()];
        return linked is [Guid one] ? one : place.SkillAreaSubjectIds is [var ofArea] ? ofArea : null;
    }

    /// <summary>Points with the same one linked objective share it: an objective is on an IEP once.</summary>
    private async Task AddObjectivesAsync(IndividualPlan iep, IReadOnlyList<Added> added, CatalogContent catalog, StudentSummary student, CancellationToken ct)
    {
        var points = iep.Points.ToDictionary(p => p.SkillItemId);
        IReadOnlySet<Guid> careTeam = await WithAccessAsync(student, ct);
        IReadOnlyDictionary<Guid, ChecklistMasteryRule> checklistRules = await ChecklistRulesAsync(added, ct);
        foreach (IGrouping<Guid?, Added> group in added.GroupBy(a => catalog.OnlyObjectiveOf(a.Item.SkillItemId)?.Id).Where(g => g.Key is not null))
        {
            Added[] covered = [.. group];
            SkillItemObjective objective = catalog.OnlyObjectiveOf(covered[0].Item.SkillItemId)!;
            MasteryRule? own = objective.MasteryRule
                ?? covered.Select(a => a.Item.Checklist).OfType<ApprovedChecklist>().Select(c => checklistRules[c.Id])
                    .Select(r => new MasteryRule(r.Sessions, r.Consecutive)).FirstOrDefault();
            MasteryRule rule = own ?? catalog.Starting.Template.Settings.MasteryRule;
            iep.AddObjective(
                new PickedObjective(
                    objective.Id, Text(objective.Performance), Text(objective.Condition), Text(objective.Criterion),
                    Enum.Parse<MeasurementType>(objective.MeasurementType), objective.Target, rule.Sessions, rule.Consecutive, own is null,
                    objective.SuggestedStrategy is { } strategy ? Entry(strategy) : null,
                    objective.SuggestedFamilyActivity is { } activity ? Text(activity) : null),
                [.. covered.Select(a => points[a.Item.SkillItemId])],
                covered.Select(a => (Guid?)a.AuthorId).FirstOrDefault(a => careTeam.Contains(a!.Value)));
        }
    }

    /// <summary>The mastery rule of each checklist the items came from, in the version the diagnosis used.</summary>
    private async Task<IReadOnlyDictionary<Guid, ChecklistMasteryRule>> ChecklistRulesAsync(IReadOnlyList<Added> added, CancellationToken ct)
    {
        var versions = added.Select(a => a.Item.Checklist).OfType<ApprovedChecklist>().Distinct().ToDictionary(c => c.Id, c => c.VersionNumber);
        return versions.Count == 0
            ? new Dictionary<Guid, ChecklistMasteryRule>()
            : (await checklists.GetVersionsAsync(versions, ct)).ToDictionary(v => v.ChecklistId, v => v.MasteryRule);
    }

    /// <summary>The care team members who work in the student's branch now: the others have no access, so they cannot be
    /// responsible.</summary>
    private async Task<IReadOnlySet<Guid>> WithAccessAsync(StudentSummary student, CancellationToken ct)
    {
        Guid[] members = [.. (await careTeams.GetMembersAsync([student.Id], ct)).Select(m => m.UserId)];
        return (await users.GetTeachersAndSpecialistsAsync([student.BranchId], members, ct)).Select(w => w.UserId).ToHashSet();
    }

    /// <summary>
    /// For each domain, what the section of the diagnosis says and then the names of its strengths and weak points, a line for
    /// each. A section is of a discipline and not of a domain, so its text goes to the domain that most of its items are in. The
    /// text has no language, so it is in both.
    /// </summary>
    private static void AddPresentLevels(IndividualPlan iep, ApprovedDiagnosis diagnosis, IReadOnlyDictionary<Guid, SkillItemPlace> places)
    {
        ILookup<Guid, ApprovedSection> texts = diagnosis.Sections.Where(s => s.Items.Count > 0)
            .ToLookup(s => s.Items.GroupBy(i => places[i.SkillItemId].Domain.Id).OrderByDescending(g => g.Count()).First().Key);
        ILookup<Guid, ApprovedItem> items = diagnosis.Sections.SelectMany(s => s.Items).ToLookup(i => places[i.SkillItemId].Domain.Id);
        foreach (EntryName domain in places.Values.Select(p => p.Domain).DistinctBy(d => d.Id))
        {
            BilingualText strengths = Lines(texts[domain.Id].Select(s => s.Strengths), items[domain.Id].Where(i => i.IsStrength));
            BilingualText needs = Lines(texts[domain.Id].Select(s => s.Needs), items[domain.Id].Where(i => i.IsWeakPoint));
            if (strengths.Ar is not null || needs.Ar is not null)
            {
                iep.AddPresentLevel(Entry(domain), strengths, needs);
            }
        }
    }

    private static BilingualText Lines(IEnumerable<string?> texts, IEnumerable<ApprovedItem> named)
    {
        string[] written = [.. texts.OfType<string>()];
        ApprovedItem[] listed = [.. named];
        return written.Length + listed.Length == 0
            ? new BilingualText(null, null)
            : new BilingualText(string.Join('\n', [.. written, .. listed.Select(i => i.NameAr)]), string.Join('\n', [.. written, .. listed.Select(i => i.NameEn)]));
    }

    public static PickedAgeRange? AgeRangeOf(LinkedAgeRange? found) => found is { } range
        ? new PickedAgeRange(new PickedEntry(range.Id, range.Code, range.NameAr, range.NameEn), range.StartMonths, range.EndMonths)
        : null;

    public static PickedTemplate TemplateOf(IepTemplate template)
    {
        IepTemplateSettings s = template.Settings;
        return new PickedTemplate(
            new PickedEntry(template.Id, template.Code, template.NameAr, template.NameEn),
            new IepSettings(
                s.Length, s.LengthMonths, s.NoticeDays, s.GraceDays, s.BehaviourPlan, s.TransitionPlan, s.FamilyRole, s.Consultation,
                s.SessionsWithoutImprovement, s.DaysWithoutSession, s.FollowUpCheckDays, s.MasteryRule.Sessions, s.MasteryRule.Consecutive, s.GuardianSees));
    }

    private static PickedEntry Entry(EntryName name) => new(name.Id, name.Code, name.NameAr, name.NameEn);

    private static BilingualText Text(LocalizedText text) => new(text.Ar, text.En);
}
