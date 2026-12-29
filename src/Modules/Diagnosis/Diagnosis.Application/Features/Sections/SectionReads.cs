using BuildingBlocks.Concurrency;
using Catalog.Contracts.Rating;
using Diagnosis.Contracts;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Contracts.Sections;
using Diagnosis.Domain;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.Sections;

/// <summary>A section with its items and tools of now, its diagnosis, and what the caller may do with it.</summary>
internal sealed record FoundSection(DiagnosisSection Section, EducationalDiagnosis Diagnosis, SectionRights Rights)
{
    public bool IsUnsigned => Diagnosis.IsOpen && Section.State != SectionState.Signed;

    public bool MayFill => Rights.MayFill(Section.AssigneeId);

    public bool CanFill => IsUnsigned && MayFill;
}

/// <summary>What a change of a section asks of the caller.</summary>
internal enum SectionRight
{
    Fill,

    /// <summary>To fill it, and the permission <c>diagnosis.items.edit</c>.</summary>
    EditItems,
    Supervise,
}

/// <summary>Sections as the API shows them, and the checks every handler starts with: scope (404), right (403), state
/// (409).</summary>
internal sealed class SectionReads(
    DiagnosisDbContext db, DiagnosisAccess access, PeopleReads people, StudentAgeReads ages, TodayReads today,
    IRatingScaleDirectory ratingScale, ISessionResultsOfItems sessionResults)
{
    /// <summary>For a reader of the student's diagnosis: 404 for everyone else.</summary>
    public async Task<Result<FoundSection>> FindAsync(Guid id, CancellationToken ct, bool withRemovedItems = false)
    {
        if (await db.Sections.AsNoTracking().Where(s => s.Id == id)
            .Join(db.EducationalDiagnoses, s => s.EducationalDiagnosisId, d => d.Id, (_, d) => d).AsNoTracking().SingleOrDefaultAsync(ct) is not { } diagnosis
            || await access.ToSectionsAsync(diagnosis.StudentId, ct) is not { } rights)
        {
            return DiagnosisErrors.SectionNotFound;
        }

        return new FoundSection(await WithContent(db.Sections.AsNoTracking(), withRemovedItems).SingleAsync(s => s.Id == id, ct), diagnosis, rights);
    }

    /// <summary>For a reader who has the right, whatever state the section is in.</summary>
    public async Task<Result<FoundSection>> FindWithAsync(Guid id, SectionRight right, CancellationToken ct, bool withRemovedItems = false)
    {
        Result<FoundSection> found = await FindAsync(id, ct, withRemovedItems);
        return found.IsSuccess && Refusal(found.Value!, right) is { } refusal ? refusal : found;
    }

    /// <summary>For a change of an unsigned section; tracked. The changes of a diagnosis and its sections run one after the
    /// other from here to the end of the command.</summary>
    public Task<Result<FoundSection>> FindToChangeAsync(
        Guid id, SectionRight right, uint? expectedVersion, CancellationToken ct, bool withRemovedItems = false) =>
        FindToChangeAsync(id, right, mustBeSigned: false, expectedVersion, withRemovedItems, ct);

    /// <summary>The same for a section that has to be signed.</summary>
    public Task<Result<FoundSection>> FindSignedToChangeAsync(Guid id, SectionRight right, uint? expectedVersion, CancellationToken ct) =>
        FindToChangeAsync(id, right, mustBeSigned: true, expectedVersion, withRemovedItems: false, ct);

    private async Task<Result<FoundSection>> FindToChangeAsync(
        Guid id, SectionRight right, bool mustBeSigned, uint? expectedVersion, bool withRemovedItems, CancellationToken ct)
    {
        if (await db.Sections.Where(s => s.Id == id)
            .Join(db.EducationalDiagnoses, s => s.EducationalDiagnosisId, d => d.Id, (_, d) => new { d.Id, d.StudentId }).SingleOrDefaultAsync(ct) is not { } of)
        {
            return DiagnosisErrors.SectionNotFound;
        }

        // The lock first: whoever is taken off the care team before it is held has no right left here.
        await db.LockDiagnosisAsync(of.Id, ct);
        if (await access.ToSectionsAsync(of.StudentId, ct) is not { } rights)
        {
            return DiagnosisErrors.SectionNotFound;
        }

        FoundSection found = new(
            await WithContent(db.Sections, withRemovedItems).SingleAsync(s => s.Id == id, ct), await db.EducationalDiagnoses.SingleAsync(d => d.Id == of.Id, ct), rights);
        if (Refusal(found, right) is { } refusal)
        {
            return refusal;
        }

        return !found.Diagnosis.IsOpen ? DiagnosisErrors.DiagnosisNotOpen
            : mustBeSigned != (found.Section.State == SectionState.Signed) ? (mustBeSigned ? DiagnosisErrors.SectionNotSigned : DiagnosisErrors.SectionSigned)
            : expectedVersion is { } expected && expected != found.Section.Version ? ConcurrencyErrors.Conflict
            : found;
    }

    private static Error? Refusal(FoundSection found, SectionRight right) => right switch
    {
        SectionRight.Supervise => found.Rights.IsSupervisor ? null : DiagnosisErrors.SectionSupervisorOnly,
        _ when !found.MayFill => DiagnosisErrors.SectionNotYours,
        SectionRight.EditItems when !found.Rights.MayEditItems => DiagnosisErrors.ItemsPermission,
        _ => null,
    };

    /// <summary>The sections of these diagnoses with their content, in the order they were picked.</summary>
    public static IQueryable<DiagnosisSection> OfDiagnoses(IQueryable<DiagnosisSection> sections, IReadOnlyCollection<Guid> diagnosisIds) =>
        WithContent(sections).Where(s => diagnosisIds.Contains(s.EducationalDiagnosisId)).OrderBy(s => s.PickedAt).ThenBy(s => s.Id);

    /// <summary>What was removed from the section, or replaced, stays in the database.</summary>
    private static IQueryable<DiagnosisSection> WithContent(IQueryable<DiagnosisSection> sections, bool withRemovedItems = false) => sections
        .Include(s => s.Items.Where(i => withRemovedItems || i.RemovedAt == null)).ThenInclude(i => i.Proposals.Where(p => p.ReplacedAt == null))
        .Include(s => s.Items.Where(i => withRemovedItems || i.RemovedAt == null)).ThenInclude(i => i.Decision)
        .Include(s => s.Items.Where(i => withRemovedItems || i.RemovedAt == null)).ThenInclude(i => i.Places)
        .Include(s => s.Tools.Where(t => t.RemovedAt == null)).Include(s => s.Checklists).AsSplitQuery();

    /// <summary>The report the section is completed from now.</summary>
    public IQueryable<OutsideReport> OutsideReportOf(Guid sectionId) => db.OutsideReports.Where(r => r.SectionId == sectionId && r.ReplacedAt == null);

    /// <summary>The sections of one diagnosis, in the order they were picked.</summary>
    /// <param name="may">The caller's access to the student.</param>
    public async Task<IReadOnlyList<SectionSummary>> SummariesAsync(EducationalDiagnosis diagnosis, StudentAccess may, CancellationToken ct)
    {
        bool isOpen = diagnosis.IsOpen;
        var rows = await db.Sections.AsNoTracking().Where(s => s.EducationalDiagnosisId == diagnosis.Id).OrderBy(s => s.PickedAt).ThenBy(s => s.Id)
            .Select(s => new
            {
                s.Id,
                Discipline = new CatalogName(s.DisciplineId, s.DisciplineCode, s.DisciplineNameAr, s.DisciplineNameEn),
                s.State,
                IsUnsigned = isOpen && s.State != SectionState.Signed,
                s.AssigneeId,
                s.ReturnReason,
                s.SignedBy,
                s.SignedAt,
                ItemCount = db.SectionItems.Count(i => i.SectionId == s.Id && i.RemovedAt == null),
                Answered = db.SectionItems.Count(i => i.SectionId == s.Id && i.RemovedAt == null && (i.Rating != null || i.Value != null || i.YesNo != null)),
                IsFromOutsideReport = db.OutsideReports.Any(r => r.SectionId == s.Id && r.ReplacedAt == null),
            }).ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        FillRights rights = await access.ToFillAsync(diagnosis.StudentId, may, ct);
        IReadOnlySet<(Guid Student, Guid User)> onCareTeam = await access.OnCareTeamsAsync(
            [.. rows.Where(r => r.IsUnsigned).Select(r => r.AssigneeId).OfType<Guid>().Distinct().Select(a => (diagnosis.StudentId, a))], ct);
        IReadOnlySet<Guid> hidden = await db.HiddenAsync([.. rows.Select(r => r.Id)], ct);
        IReadOnlyDictionary<Guid, DiagnosisActor> actors = await people.ActorsAsync(rows.SelectMany(r => new[] { r.AssigneeId, r.SignedBy }), ct);
        return
        [
            .. rows.Select(r => new SectionSummary(
                r.Id, r.Discipline, r.State.ToString(), Actor(actors, r.AssigneeId),
                r.IsUnsigned && r.AssigneeId is { } assignee && !onCareTeam.Contains((diagnosis.StudentId, assignee)),
                r.IsFromOutsideReport, r.Answered, r.ItemCount, r.State == SectionState.Returned ? r.ReturnReason : null,
                Actor(actors, r.SignedBy), r.SignedAt, r.IsUnsigned && rights.MayFill(r.AssigneeId), hidden.Contains(r.Id))),
        ];
    }

    public async Task<SectionDetails> DetailsAsync(FoundSection found, CancellationToken ct)
    {
        DiagnosisSection s = found.Section;
        SectionRights rights = found.Rights;
        bool isReturned = s.State == SectionState.Returned;
        OutsideReport? report = await OutsideReportOf(s.Id).AsNoTracking().SingleOrDefaultAsync(ct);
        bool mayOpenReport = MayOpenOutsideReport(found);
        DiagnosisStudent student = PeopleReads.NameOf(rights.Student);
        IReadOnlyDictionary<Guid, DiagnosisActor> actors = await people.ActorsAsync(
            [
                s.AssigneeId, s.ReturnedBy, s.SignedBy, report?.AddedBy, .. s.Checklists.Select(c => (Guid?)c.AddedBy),
                .. s.CurrentItems.SelectMany(i => new[] { i.Proposal?.ProposedBy, i.Decision?.ConfirmedBy }),
            ], ct);
        int age = await ages.InMonthsAsync(found.Diagnosis, rights.Student, ct);
        SectionResults results = s.Results(found.Diagnosis.WeakPointLine, age);
        HashSet<Guid> weakPoints = [.. results.WeakPoints];
        var itemIds = s.CurrentItems.ToDictionary(i => i.SkillItemId, i => i.Id);
        (IReadOnlyList<SectionChecklistResult> checklists, IReadOnlyList<SkillAreaResult> skillAreas) = PercentagesOf(s, results, actors);
        (IReadOnlyDictionary<Guid, EarlierResult> earlier, IReadOnlyList<SignedRatingMeaning>? earlierMeanings) = await EarlierAsync(found, student.BranchId, ct);

        // For whoever rates an item again, so not once the diagnosis is closed.
        IReadOnlyDictionary<Guid, LinkedSessionResults> linked = found.Diagnosis is { IsOpen: true, PreviousDiagnosisId: not null }
            ? await sessionResults.GetAsync(student.Id, itemIds.Keys, ct) : new Dictionary<Guid, LinkedSessionResults>();
        IReadOnlyList<SignedRatingMeaning> meaningsNow = await ratingScale.NowAsync(ct);
        return new SectionDetails(
            s.Id, found.Diagnosis.Id, found.Diagnosis.State.ToString(), student, DisciplineOf(s), s.State.ToString(), Actor(actors, s.AssigneeId), s.AssignedAt,
            await IsToReassignAsync(found, ct),
            isReturned ? s.ReturnReason : null, isReturned ? Actor(actors, s.ReturnedBy) : null, isReturned ? s.ReturnedAt : null,
            Actor(actors, s.SignedBy), s.SignedAt,
            report is null ? null : new SectionOutsideReport(
                report.CentreName, mayOpenReport ? report.FileName : null, report.ContentType, mayOpenReport ? report.SizeBytes : null,
                actors[report.AddedBy], report.AddedAt),
            s.Observations, s.Strengths, s.Needs, s.Note, s.IsNoteInternal,
            [.. s.CurrentTools.Select(t => new ToolResultItem(NameOf(t.Tool), t.AppliedOn, [.. t.Scores.Select(x => new ToolScoreItem(x.Name, x.Value))]))],
            [
                .. s.CurrentItems.Select(i => ToItem(
                    i, age, weakPoints.Contains(i.SkillItemId), earlier.GetValueOrDefault(i.SkillItemId), linked.GetValueOrDefault(i.SkillItemId), actors)),
            ],
            (s.RatingMeanings ?? meaningsNow).ToItems(),
            itemIds.Keys.Any(earlier.ContainsKey) ? (earlierMeanings ?? meaningsNow).ToItems() : null,
            checklists, skillAreas, found.Diagnosis.WeakPointLine,
            [.. results.DefaultProposals.Select(p => new DefaultItemProposal(itemIds[p.SkillItemId], p.Decision.ToString(), p.Priority))],
            CanFill: found.CanFill,
            CanEditItems: found.CanFill && rights.MayEditItems,
            CanReturn: rights.IsSupervisor && found.Diagnosis.IsOpen && s.State == SectionState.Signed,
            CanAssign: rights.IsSupervisor && found.IsUnsigned,
            CanCompleteFromOutsideReport: rights.IsSupervisor && found.IsUnsigned,
            CanOpenOutsideReport: report is not null && mayOpenReport,
            IsHiddenFromGuardian: (await db.HiddenAsync([s.Id], ct)).Count > 0,
            s.Version);
    }

    public static bool MayOpenOutsideReport(FoundSection found) => found.Rights.MayOpenFiles || found.CanFill;

    public static CatalogName DisciplineOf(DiagnosisSection section) =>
        new(section.DisciplineId, section.DisciplineCode, section.DisciplineNameAr, section.DisciplineNameEn);

    public static CatalogName NameOf(PickedEntry entry) => new(entry.Id, entry.Code, entry.NameAr, entry.NameEn);

    private static DiagnosisActor? Actor(IReadOnlyDictionary<Guid, DiagnosisActor> actors, Guid? id) => id is { } known ? actors[known] : null;

    /// <summary>The checklists of the section and the skill areas of their items, with what the answers come to.</summary>
    private static (IReadOnlyList<SectionChecklistResult> Checklists, IReadOnlyList<SkillAreaResult> SkillAreas) PercentagesOf(
        DiagnosisSection section, SectionResults results, IReadOnlyDictionary<Guid, DiagnosisActor> actors)
    {
        SectionSkillItem[] items = [.. section.CurrentItems];
        var names = items.SelectMany(i => i.Places).DistinctBy(p => (p.ChecklistId, p.SectionKey))
            .ToDictionary(p => (p.ChecklistId, p.SectionKey), SectionNameOf);
        ILookup<Guid, ChecklistSectionResult> sections = results.ChecklistSections
            .ToLookup(p => p.ChecklistId, p => new ChecklistSectionResult(names[(p.ChecklistId, p.Section)], p.Percentage));
        var areas = items.DistinctBy(i => i.SkillAreaId).ToDictionary(i => i.SkillAreaId, SkillAreaOf);
        return (
            [
                .. section.Checklists.OrderBy(c => c.AddedAt).ThenBy(c => c.Id).Select(c => new SectionChecklistResult(
                    c.ChecklistId, new ChecklistName(c.NameAr, c.NameEn), c.VersionNumber, actors[c.AddedBy], c.AddedAt, [.. sections[c.ChecklistId]])),
            ],
            [.. results.SkillAreas.Select(a => new SkillAreaResult(areas[a.SkillAreaId], a.Percentage))]);
    }

    public static CatalogName SkillAreaOf(SectionSkillItem i) => new(i.SkillAreaId, i.SkillAreaCode, i.SkillAreaNameAr, i.SkillAreaNameEn);

    public static UnitName? UnitOf(SectionSkillItem i) => i.UnitAr is null && i.UnitEn is null ? null : new UnitName(i.UnitAr, i.UnitEn);

    public static Proposal? ProposalOf(SectionSkillItem i, IReadOnlyDictionary<Guid, DiagnosisActor> actors) =>
        i.Proposal is not { } p ? null : new Proposal(p.Decision.ToString(), p.Priority, p.Note, p.IsNoteInternal, actors[p.ProposedBy], p.ProposedAt);

    private static ConfirmedDecision? DecisionOf(SectionSkillItem i, IReadOnlyDictionary<Guid, DiagnosisActor> actors) =>
        i.Decision is not { } d ? null : new ConfirmedDecision(d.Decision.ToString(), d.Priority, d.Note, d.IsNoteInternal, actors[d.ConfirmedBy], d.ConfirmedAt);

    private static ChecklistName SectionNameOf(SectionItemPlace place) => new(place.SectionAr, place.SectionEn);

    private static SectionItem ToItem(
        SectionSkillItem i, int age, bool isWeakPoint, EarlierResult? earlier, LinkedSessionResults? linked, IReadOnlyDictionary<Guid, DiagnosisActor> actors) => new(
        i.Id, i.SkillItemId, i.NameAr, i.NameEn, i.Type.ToString(), SkillAreaOf(i),
        UnitOf(i), i.Target, i.Direction?.ToString(), i.Rating, i.Value,
        i.YesNo?.ToString(), i.Note, i.IsNoteInternal, i.AgeFromMonths, i.AgeToMonths, i.ToSkillItem().IsAbove(age),
        i.Place?.ChecklistId, i.Place is { } place ? SectionNameOf(place) : null, isWeakPoint, ProposalOf(i, actors), DecisionOf(i, actors), earlier,
        linked);

    /// <summary>What the items of a re-diagnosis came to in the same section of the diagnosis it started from. That one is
    /// approved, so it is read and not copied: an item that is added later has its earlier result too. With the wording of the
    /// ratings that section was signed with.</summary>
    private async Task<(IReadOnlyDictionary<Guid, EarlierResult> Results, IReadOnlyList<SignedRatingMeaning>? Meanings)> EarlierAsync(
        FoundSection found, Guid branchId, CancellationToken ct)
    {
        if (found.Diagnosis.PreviousDiagnosisId is not { } previousId
            || await db.Sections.Where(s => s.EducationalDiagnosisId == previousId && s.DisciplineId == found.Section.DisciplineId)
                .Join(db.EducationalDiagnoses, s => s.EducationalDiagnosisId, d => d.Id,
                    (s, d) => new { s.Id, s.SignedAt, s.RatingMeanings, Line = d.WeakPointLineOverride ?? EducationalDiagnosis.SchoolWideWeakPointLine, d.ApprovedAgeInMonths })
                .SingleOrDefaultAsync(ct) is not { } earlier)
        {
            return (new Dictionary<Guid, EarlierResult>(), null);
        }

        List<SectionSkillItem> items = await db.SectionItems.AsNoTracking()
            .Where(i => i.SectionId == earlier.Id && i.RemovedAt == null && (i.Rating != null || i.Value != null || i.YesNo != null)).ToListAsync(ct);
        HashSet<Guid> weakPoints =
            [.. SectionResults.Calculate([.. items.Select(i => i.ToSkillItem())], earlier.Line, earlier.ApprovedAgeInMonths!.Value).WeakPoints];
        DateOnly signedOn = await today.InBranchAsync(branchId, earlier.SignedAt!.Value, ct);
        return (items.ToDictionary(i => i.SkillItemId, i => new EarlierResult(
            i.Type.ToString(), UnitOf(i), i.Target, i.Direction?.ToString(), i.Rating, i.Value, i.YesNo?.ToString(), weakPoints.Contains(i.SkillItemId), signedOn)),
            earlier.RatingMeanings);
    }

    /// <summary>Whether it is not signed and its assignee is no longer on the care team.</summary>
    private async Task<bool> IsToReassignAsync(FoundSection found, CancellationToken ct) =>
        found.IsUnsigned && found.Section.AssigneeId is { } assignee
            && (await access.OnCareTeamsAsync([(found.Rights.Student.Id, assignee)], [found.Rights.Student], ct)).Count == 0;
}
