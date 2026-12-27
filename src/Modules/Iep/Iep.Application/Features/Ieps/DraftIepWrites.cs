using BuildingBlocks.Definitions;
using BuildingBlocks.Outbox;
using Catalog.Contracts;
using Catalog.Contracts.AgeRanges;
using Catalog.Contracts.IepTemplates;
using Catalog.Contracts.Objectives;
using Catalog.Contracts.Offer;
using Diagnosis.Contracts.EducationalDiagnoses;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Infrastructure.Persistence;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>
/// Fills a Draft IEP: the points and the present level from the diagnosis, the shape and the settings from the IEP template of
/// the student's age, the linked session forms, and an objective where the catalog links exactly one to a point. It never picks
/// among several and never writes one. Without a new diagnosis, all of that comes from the current IEP. Either way the Draft takes what
/// <see cref="CarryOverWrites"/> carries over from the IEP before it.
/// </summary>
internal sealed class DraftIepWrites(
    IepDbContext db, IApprovedDiagnosisDirectory diagnoses, IStudentDirectory students, CareTeamReads careTeams, IIepTemplateDirectory templates,
    ISkillItemDirectory skillItems, ObjectiveOfferReads offers, SessionFormOfferReads forms, IPickedEntryDirectory picked, IDefinitionDirectory definitions, BranchDateReads dates,
    CarryOverWrites carryOver)
{
    /// <summary>The outcome of a diagnosis that gives an IEP.</summary>
    public const string Eligible = "Eligible";

    private const string AddToIep = "AddToIep";

    /// <summary>An item the diagnosis decided to add, with the section it is in.</summary>
    private sealed record Added(ApprovedItem Item, Guid AuthorId);

    /// <summary>What the catalog says now about the student's age and the items.</summary>
    private sealed record CatalogContent(
        StartingIepTemplate Starting, IReadOnlyDictionary<Guid, SkillItemPlace> Places, IReadOnlyDictionary<Guid, IReadOnlyList<OfferedObjective>> Objectives,
        IReadOnlyList<PickedEntry> SessionForms)
    {
        /// <summary>The one linked objective of the item; null when there are several or none.</summary>
        public OfferedObjective? OnlyObjectiveOf(Guid skillItem) => Objectives[skillItem] is [var only] ? only : null;

        /// <summary>The entries that the IEP may store.</summary>
        public HashSet<Guid> Ids() =>
        [
            Starting.Template.Id, .. new[] { Starting.AgeRange?.Id }.OfType<Guid>(), .. Places.Values.Select(p => p.Domain.Id), .. Objectives.Keys,
            .. Objectives.Keys.Select(OnlyObjectiveOf).OfType<OfferedObjective>().SelectMany(ObjectiveOfferReads.IdsOf),
            .. SessionForms.Select(f => f.Id),
        ];
    }

    /// <summary>Puts a Draft from this approved diagnosis on the context, with the first line of its history and its event. The caller took the
    /// lock of the student's IEPs, found no Draft, and sees to it that it is saved.</summary>
    /// <param name="by">Who approved the diagnosis, or asked for a new Draft.</param>
    public async Task<Guid> AddAsync(Guid diagnosisId, Guid by, DateTimeOffset now, CancellationToken ct)
    {
        ApprovedDiagnosis diagnosis = (await diagnoses.GetAsync([diagnosisId], ct)).Single();
        StudentSummary student = (await students.GetAsync([diagnosis.StudentId], ct)).Single();
        IndividualPlan iep = await WriteAsync(diagnosis, student, by, now, ct);
        IndividualPlan? earlier = await carryOver.EarlierAsync(student.Id, ct);
        return Add(iep, earlier is null ? [] : await carryOver.CarryAsync(earlier, iep, student, by, now, ct), by, now);
    }

    /// <summary>The same for the next IEP without a re-diagnosis.</summary>
    /// <param name="current">The Active one, with its parts and its objectives. It does not change.</param>
    /// <param name="by">Who asked for it.</param>
    public async Task<Guid> AddNextAsync(IndividualPlan current, StudentSummary student, Guid by, DateTimeOffset now, CancellationToken ct)
    {
        DateOnly today = BranchDateReads.DateIn(await dates.ZoneAsync(student.BranchId, ct), now);

        // The student is without an IEP when the current one ends before the next one is active.
        DateOnly activateBy = current.EndDate!.Value < today ? today : current.EndDate.Value;
        IReadOnlySet<Guid> retired = await carryOver.RetiredAsync(current.SessionForms.Select(f => f.SessionFormId), ct);
        var next = IndividualPlan.NextOf(current, activateBy, StudentAge.InMonths(student.DateOfBirth, today), retired, by, now);
        return Add(
            next, [.. await carryOver.CarryAsync(current, next, student, by, now, ct), .. CarryOverWrites.LeftOutForms(current, retired)], by, now);
    }

    /// <param name="carried">What the history says of the IEP before it.</param>
    private Guid Add(IndividualPlan iep, IReadOnlyList<IepChange> carried, Guid by, DateTimeOffset now)
    {
        db.Ieps.Add(iep);
        db.History.Add(IepHistoryEntry.Of(
            iep.Id, IepHistoryKind.Created,
            [
                new IepChange("template", null, IepValue.Of(iep.Template)),
                .. iep.AgeRange is { } range ? [new IepChange("ageRange", null, IepValue.Of(range.Entry))] : Array.Empty<IepChange>(),
                .. iep.SessionForms.Count > 0
                    ? [new IepChange("sessionForms", null, IepValue.NamesOf(iep.SessionForms.Select(f => f.Entry)))] : Array.Empty<IepChange>(),
                .. carried,
            ],
            by, now));
        db.Outbox().Enqueue(new IepDraftCreated(Guid.CreateVersion7(), now, iep.Id, iep.StudentId, by));
        return iep.Id;
    }

    private async Task<IndividualPlan> WriteAsync(ApprovedDiagnosis diagnosis, StudentSummary student, Guid by, DateTimeOffset now, CancellationToken ct)
    {
        TimeZoneInfo zone = await dates.ZoneAsync(student.BranchId, ct);
        int age = StudentAge.InMonths(student.DateOfBirth, BranchDateReads.DateIn(zone, now));

        // By priority, so that the first point of an objective is the most important one.
        Added[] added =
        [
            .. diagnosis.Sections.SelectMany(s => s.Items.Where(i => i.Decision == AddToIep).Select(i => new Added(i, s.AuthorId)))
                .OrderBy(a => a.Item.Priority ?? int.MaxValue),
        ];
        IReadOnlySet<Guid> careTeam = await careTeams.WithAccessAsync(student, ct);

        // Nothing says the discipline of a person but the sections they signed.
        Guid[] disciplines = [.. diagnosis.Sections.Where(s => careTeam.Contains(s.AuthorId)).Select(s => s.Discipline.Id).Distinct()];
        CatalogContent catalog = await KeepAsync(age, diagnosis, added, disciplines, ct);

        var iep = IndividualPlan.Draft(
            diagnosis.StudentId, diagnosis.Id, BranchDateReads.DateIn(zone, diagnosis.ApprovedAt).AddDays(IndividualPlan.DaysToActivate), age,
            AgeRangeOf(catalog.Starting.AgeRange), TemplateOf(catalog.Starting.Template), by, now);
        await AddPointsAsync(iep, added, catalog, zone, ct);
        await AddObjectivesAsync(iep, added, catalog, careTeam, ct);
        AddPresentLevels(iep, diagnosis, catalog.Places);
        foreach (PickedEntry form in catalog.SessionForms)
        {
            iep.AttachSessionForm(form);
        }

        iep.SettleFamilyRole(now);
        return iep;
    }

    /// <summary>Reads what the IEP takes from the catalog, once none of it can be deleted until the IEP is saved. When an entry was
    /// deleted just before, it reads again: the deleted one is then gone from the answer.</summary>
    /// <param name="disciplines">Of the care team.</param>
    private async Task<CatalogContent> KeepAsync(
        int age, ApprovedDiagnosis diagnosis, IReadOnlyList<Added> added, IReadOnlyCollection<Guid> disciplines, CancellationToken ct)
    {
        Guid[] all = [.. diagnosis.Sections.SelectMany(s => s.Items).Select(i => i.SkillItemId).Distinct()];
        Guid[] toAdd = [.. added.Select(a => a.Item.SkillItemId)];
        while (true)
        {
            IReadOnlyList<OfferedObjective> offered = await offers.OfAsync(diagnosis.StudentId, toAdd, ct);
            CatalogContent content = new(
                (await templates.GetStartingAsync([age], ct))[age], await skillItems.GetPlacesAsync(all, ct),
                toAdd.ToDictionary(id => id, id => (IReadOnlyList<OfferedObjective>)[.. offered.Where(o => o.SkillItemIds.Contains(id))]),
                await forms.LinkedAsync(diagnosis.StudentId, disciplines, ct));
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

        Guid?[] linked = [.. catalog.Objectives[skillItem].Select(o => o.Objective.Goal.SubjectId).Distinct()];
        return linked is [Guid one] ? one : place.SkillAreaSubjectIds is [var ofArea] ? ofArea : null;
    }

    /// <summary>Points with the same one linked objective share it: an objective is on an IEP once.</summary>
    private async Task AddObjectivesAsync(
        IndividualPlan iep, IReadOnlyList<Added> added, CatalogContent catalog, IReadOnlySet<Guid> careTeam, CancellationToken ct)
    {
        var points = iep.Points.ToDictionary(p => p.SkillItemId);
        IReadOnlyDictionary<Guid, MasteryRule> checklistRules = await offers.ChecklistRulesAsync(added.Select(a => a.Item), ct);
        foreach (IGrouping<Guid?, Added> group in added.GroupBy(a => catalog.OnlyObjectiveOf(a.Item.SkillItemId)?.Objective.Id).Where(g => g.Key is not null))
        {
            Added[] covered = [.. group];
            iep.AddObjective(
                ObjectiveOfferReads.Picked(
                    catalog.OnlyObjectiveOf(covered[0].Item.SkillItemId)!,
                    covered.Select(a => checklistRules.GetValueOrDefault(a.Item.SkillItemId)).FirstOrDefault(r => r is not null),
                    catalog.Starting.Template.Settings.MasteryRule),
                [.. covered.Select(a => points[a.Item.SkillItemId])],
                covered.Select(a => (Guid?)a.AuthorId).FirstOrDefault(a => careTeam.Contains(a!.Value)));
        }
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

    private static PickedEntry Entry(EntryName name) => ObjectiveOfferReads.Entry(name);
}
