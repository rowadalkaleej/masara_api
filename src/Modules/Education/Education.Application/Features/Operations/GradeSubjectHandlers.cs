using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Education.Application.Features.Calendar;
using Education.Contracts;
using Education.Contracts.Operations;
using Education.Domain;
using Education.Domain.Calendar;
using Education.Domain.Operations;
using Education.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Education.Application.Features.Operations;

internal sealed class ListGradeSubjectsHandler(EducationDbContext db)
    : IQueryHandler<ListGradeSubjectsQuery, IReadOnlyList<GradeSubjectItem>>
{
    public async Task<Result<IReadOnlyList<GradeSubjectItem>>> HandleAsync(ListGradeSubjectsQuery query, CancellationToken ct = default)
    {
        IQueryable<GradeSubject> rows = db.GradeSubjects.AsNoTracking();
        if (query.GradeId is { } grade)
        {
            rows = rows.Where(g => g.GradeId == grade);
        }

        if (query.SubjectId is { } subject)
        {
            rows = rows.Where(g => g.SubjectId == subject);
        }

        if (!query.AllPrograms)
        {
            rows = rows.Where(g => g.ProgramId == query.ProgramId);
        }

        GradeSubjectTimeline timeline = await GradeSubjectTimeline.LoadAsync(db, ct);
        TermRef? term = null;
        if (query.TermId is { } termId && (term = timeline.Find(termId)) is not { Regular: true })
        {
            return EducationErrors.GradeSubjectTermInvalid;
        }

        List<GradeSubject> links = await rows.ToListAsync(ct);
        IReadOnlyList<GradeSubjectItem> items = await GradeSubjectTimeline.MapAsync(db, timeline, links, term, query.TermId is not null, ct);
        return Result.Success(items);
    }
}

/// <summary>Sets one grade's row of the grade × subject matrix (FR-EDU-050…053) from a term onwards.</summary>
internal sealed class SetGradeSubjectsHandler(EducationDbContext db, IDefinitionDirectory directory, TimeProvider clock)
    : ICommandHandler<SetGradeSubjectsCommand, IReadOnlyList<GradeSubjectItem>>
{
    public Task<Result<IReadOnlyList<GradeSubjectItem>>> HandleAsync(SetGradeSubjectsCommand command, CancellationToken ct = default) =>
        GradeSubjectWrites.ApplyAsync(
            db, directory, clock, command.ProgramId, command.TermId,
            [.. command.Cells.Select(c => (command.GradeId, c.SubjectId, c.Requirement))],
            g => g.GradeId == command.GradeId, ct);
}

/// <summary>The "by subject" edit: one subject's column of the matrix from a term onwards.</summary>
internal sealed class SetSubjectGradesHandler(EducationDbContext db, IDefinitionDirectory directory, TimeProvider clock)
    : ICommandHandler<SetSubjectGradesCommand, IReadOnlyList<GradeSubjectItem>>
{
    public Task<Result<IReadOnlyList<GradeSubjectItem>>> HandleAsync(SetSubjectGradesCommand command, CancellationToken ct = default) =>
        GradeSubjectWrites.ApplyAsync(
            db, directory, clock, command.ProgramId, command.TermId,
            [.. command.Cells.Select(c => (c.GradeId, command.SubjectId, c.Requirement))],
            g => g.SubjectId == command.SubjectId, ct);
}

internal sealed class ListGradeSubjectTermsHandler(EducationDbContext db, TimeProvider clock)
    : IQueryHandler<ListGradeSubjectTermsQuery, IReadOnlyList<GradeSubjectTermItem>>
{
    public async Task<Result<IReadOnlyList<GradeSubjectTermItem>>> HandleAsync(ListGradeSubjectTermsQuery query, CancellationToken ct = default)
    {
        GradeSubjectTimeline timeline = await GradeSubjectTimeline.LoadAsync(db, ct);
        TermRef? current = timeline.Default(GradeSubjectWrites.Today(clock));
        return timeline.Terms.Where(t => t.Pickable)
            .Select(t => new GradeSubjectTermItem(t.Id, t.YearId, t.YearNameAr, t.YearNameEn, t.NameAr, t.NameEn, t.StartDate, t.EndDate, t.Id == current?.Id))
            .ToList();
    }
}

/// <summary>A term as the timeline sees it. Changes start only in regular terms of years that are not archived
/// (<c>Pickable</c>); every term is kept so a period still resolves if its term later becomes supplementary.</summary>
internal sealed record TermRef(
    Guid Id, Guid YearId, string YearNameAr, string YearNameEn, string NameAr, string NameEn, DateOnly StartDate, DateOnly EndDate, bool Regular, bool Open)
{
    public bool Pickable => Regular && Open;
}

/// <summary>
/// The organization's terms grade-subject periods are measured in, and the rules that read and change periods. A period
/// covers term T when it started on or before T and ends (its end term starts) after T.
/// </summary>
internal sealed class GradeSubjectTimeline
{
    private readonly Dictionary<Guid, TermRef> byId;

    private GradeSubjectTimeline(List<TermRef> terms)
    {
        Terms = terms;
        byId = terms.ToDictionary(t => t.Id);
    }

    public IReadOnlyList<TermRef> Terms { get; }

    public static async Task<GradeSubjectTimeline> LoadAsync(EducationDbContext db, CancellationToken ct)
    {
        var rows = await (
            from t in db.AcademicTerms.AsNoTracking()
            join y in db.AcademicYears.AsNoTracking() on t.AcademicYearId equals y.Id
            select new { t.Id, YearId = y.Id, y.NameAr, y.NameEn, TermAr = t.NameAr, TermEn = t.NameEn, t.StartDate, t.EndDate, y.Status, t.Kind }).ToListAsync(ct);
        return new(
        [
            .. rows.OrderBy(r => r.StartDate)
                .Select(r => new TermRef(r.Id, r.YearId, r.NameAr, r.NameEn, r.TermAr, r.TermEn, r.StartDate, r.EndDate,
                    r.Kind == TermKind.Regular, r.Status != AcademicYearStatus.Archived)),
        ]);
    }

    public TermRef? Find(Guid id) => byId.GetValueOrDefault(id);

    /// <summary>The term a change applies from when none is chosen: the latest term that has started, otherwise the
    /// first upcoming one; null when there are no terms (changes then apply since the beginning).</summary>
    public TermRef? Default(DateOnly today) =>
        Terms.LastOrDefault(t => t.Regular && t.StartDate <= today) ?? Terms.FirstOrDefault(t => t.Regular);

    /// <summary>The start date of a period boundary; an unknown term (should not happen: terms in use cannot be deleted)
    /// counts as the far past.</summary>
    private DateOnly StartOf(Guid termId) => byId.TryGetValue(termId, out TermRef? t) ? t.StartDate : DateOnly.MinValue;

    public bool Covers(GradeSubjectPeriod p, DateOnly on) =>
        (p.StartTermId is not { } s || StartOf(s) <= on) && (p.EndTermId is not { } e || StartOf(e) > on);

    /// <summary>The period in force in <paramref name="term"/> (null term: the open one).</summary>
    public GradeSubjectPeriod? InForce(IEnumerable<GradeSubjectPeriod> periods, TermRef? term) =>
        term is null ? periods.FirstOrDefault(p => p.EndTermId is null) : periods.FirstOrDefault(p => Covers(p, term.StartDate));

    public IEnumerable<GradeSubjectPeriod> Ordered(IEnumerable<GradeSubjectPeriod> periods) =>
        periods.OrderBy(p => p.StartTermId is { } s ? StartOf(s) : DateOnly.MinValue);

    /// <summary>
    /// Applies a change from <paramref name="term"/> onwards: nothing when the link is already in that state in
    /// <paramref name="term"/>; otherwise periods starting in or after it are dropped, the period covering it ends there,
    /// and a wanted requirement opens a new period (or reopens the one that ended exactly there with the same
    /// requirement). With no term (there are none) the link restarts "since the beginning".
    /// </summary>
    public bool Apply(EducationDbContext db, GradeSubject link, List<GradeSubjectPeriod> periods, TermRef? term, SubjectRequirement? wanted)
    {
        if (InForce(periods, term)?.Requirement == wanted)
        {
            return false;
        }

        foreach (GradeSubjectPeriod p in periods.ToList())
        {
            if (term is null || p.StartTermId is { } s && StartOf(s) >= term.StartDate)
            {
                db.GradeSubjectPeriods.Remove(p);
                periods.Remove(p);
            }
            else if (p.EndTermId is not { } e || StartOf(e) > term.StartDate)
            {
                p.EndAt(term.Id);
            }
        }

        if (wanted is { } requirement)
        {
            GradeSubjectPeriod? previous = term is null ? null : periods.FirstOrDefault(p => p.EndTermId == term.Id && p.Requirement == requirement);
            if (previous is not null)
            {
                previous.EndAt(null);
            }
            else
            {
                var created = GradeSubjectPeriod.Create(link.Id, term?.Id, requirement);
                db.GradeSubjectPeriods.Add(created);
                periods.Add(created);
            }
        }

        link.Sync(periods);
        return true;
    }

    public static async Task<IReadOnlyList<GradeSubjectItem>> MapAsync(
        EducationDbContext db, GradeSubjectTimeline timeline, IReadOnlyList<GradeSubject> links, TermRef? term, bool termScoped, CancellationToken ct)
    {
        Guid[] ids = [.. links.Select(l => l.Id)];
        ILookup<Guid, GradeSubjectPeriod> periods = (await db.GradeSubjectPeriods.AsNoTracking().Where(p => ids.Contains(p.GradeSubjectId)).ToListAsync(ct))
            .ToLookup(p => p.GradeSubjectId);
        return [.. links.Select(l => Map(timeline, l, [.. periods[l.Id]], term, termScoped))];
    }

    public static GradeSubjectItem Map(GradeSubjectTimeline timeline, GradeSubject link, IReadOnlyList<GradeSubjectPeriod> periods, TermRef? term, bool termScoped)
    {
        GradeSubjectPeriod? inForce = termScoped ? timeline.InForce(periods, term) : null;
        return new(
            link.Id, link.GradeId, link.SubjectId, link.ProgramId,
            (inForce?.Requirement ?? link.Requirement).ToString(),
            termScoped ? inForce is not null : link.IsActive,
            [.. timeline.Ordered(periods).Select(p => new GradeSubjectPeriodItem(p.Id, p.StartTermId, p.EndTermId, p.Requirement.ToString()))]);
    }
}

internal static class GradeSubjectWrites
{
    /// <summary>A grade subject removed from <paramref name="term"/> takes its teaching assignments with it (teachers
    /// plan T3): those starting in or after the term are removed, those running through it end there. Without a term
    /// (there are none) every assignment of the link is removed.</summary>
    private static async Task EndAssignmentsAsync(EducationDbContext db, GradeSubjectTimeline timeline, Guid gradeSubjectId, TermRef? term, DateTimeOffset now, CancellationToken ct)
    {
        foreach (Domain.Teaching.TeachingAssignment a in await db.TeachingAssignments.Where(a => a.GradeSubjectId == gradeSubjectId).ToListAsync(ct))
        {
            DateOnly start = a.StartTermId is { } s && timeline.Find(s) is { } st ? st.StartDate : DateOnly.MinValue;
            DateOnly? end = a.EndTermId is { } e && timeline.Find(e) is { } et ? et.StartDate : null;
            if (term is null || start >= term.StartDate && a.StartTermId is not null)
            {
                db.TeachingAssignments.Remove(a);
                Teaching.AssignmentMapping.Ended(db, a, removed: true, now);
            }
            else if (term.YearId == a.AcademicYearId && (end is null || end > term.StartDate))
            {
                a.EndAt(term.Id);
                Teaching.AssignmentMapping.Ended(db, a, removed: false, now);
            }
        }
    }

    public static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    public static async Task<Result<IReadOnlyList<GradeSubjectItem>>> ApplyAsync(
        EducationDbContext db, IDefinitionDirectory directory, TimeProvider clock, Guid? programId, Guid? termId,
        IReadOnlyList<(Guid GradeId, Guid SubjectId, string? Requirement)> cells,
        System.Linq.Expressions.Expression<Func<GradeSubject, bool>> scopeFilter, CancellationToken ct)
    {
        List<FieldError> errors = [];
        Dictionary<(Guid GradeId, Guid SubjectId), SubjectRequirement?> wanted = [];
        foreach ((Guid gradeId, Guid subjectId, string? text) in cells)
        {
            SubjectRequirement? requirement = null;
            if (text is not null)
            {
                if (!Enum.TryParse(text, true, out SubjectRequirement parsed) || !Enum.IsDefined(parsed))
                {
                    errors.Add(new("cells", "validation.invalid", "Mandatory, Elective or null."));
                    continue;
                }

                requirement = parsed;
            }

            wanted[(gradeId, subjectId)] = requirement;
        }

        if (errors.Count > 0)
        {
            return new ValidationError(errors);
        }

        // The chosen term, or the default one; null without either.
        DateOnly today = Today(clock);
        TermRef? TermOf(GradeSubjectTimeline of) =>
            termId is not { } id ? of.Default(today) : of.Find(id) is { Pickable: true } chosen ? chosen : null;

        GradeSubjectTimeline timeline = await GradeSubjectTimeline.LoadAsync(db, ct);
        TermRef? term = TermOf(timeline);
        if (term is not null)
        {
            // Not shared: removing a subject also ends its assignments, and nobody may add one for it meanwhile. Another term
            // after the wait is refused and not followed: with the lock of a second year, two saves could wait for each other.
            Guid before = term.Id;
            await db.LockYearAsync(term.YearId, ct);
            timeline = await GradeSubjectTimeline.LoadAsync(db, ct);
            term = TermOf(timeline);
            if (term?.Id != before)
            {
                return EducationErrors.GradeSubjectTermInvalid;
            }
        }
        else if (termId is not null)
        {
            return EducationErrors.GradeSubjectTermInvalid;
        }

        Guid[] ids = [.. wanted.Keys.SelectMany(k => new[] { k.GradeId, k.SubjectId }).Distinct(), .. programId is { } p ? new[] { p } : []];
        IReadOnlyList<DefinitionSummary> found = await directory.GetManyAsync(ids, ct);
        DefinitionSummary? Of(Guid definitionId, string type) => found.FirstOrDefault(f => f.Id == definitionId && f.Type == type);
        if (programId is { } program && Of(program, EducationDefinitions.Program) is null
            || wanted.Keys.Any(k => Of(k.GradeId, EducationDefinitions.Grade) is null || Of(k.SubjectId, EducationDefinitions.Subject) is null))
        {
            return EducationErrors.GradeSubjectInvalid;
        }

        List<GradeSubject> links = await db.GradeSubjects
            .Where(g => g.ProgramId == programId).Where(scopeFilter).ToListAsync(ct);
        Guid[] linkIds = [.. links.Select(l => l.Id)];
        var periods = (await db.GradeSubjectPeriods.Where(x => linkIds.Contains(x.GradeSubjectId)).ToListAsync(ct))
            .GroupBy(x => x.GradeSubjectId).ToDictionary(g => g.Key, g => g.ToList());

        foreach (((Guid gradeId, Guid subjectId), SubjectRequirement? requirement) in wanted)
        {
            GradeSubject? link = links.FirstOrDefault(l => l.GradeId == gradeId && l.SubjectId == subjectId);
            if (link is null && requirement is null)
            {
                continue;
            }

            List<GradeSubjectPeriod> own = link is null ? [] : periods.GetValueOrDefault(link.Id) ?? [];
            if (requirement is not null && timeline.InForce(own, term)?.Requirement != requirement
                && (!Of(gradeId, EducationDefinitions.Grade)!.IsEffectivelyActive || !Of(subjectId, EducationDefinitions.Subject)!.IsEffectivelyActive))
            {
                // Only active grades and subjects can be given a (new) requirement; removing is always allowed.
                return EducationErrors.GradeSubjectInvalid;
            }

            if (link is null)
            {
                link = GradeSubject.Create(gradeId, subjectId, programId, requirement!.Value);
                db.GradeSubjects.Add(link);
                links.Add(link);
            }

            periods[link.Id] = own;
            if (timeline.Apply(db, link, own, term, requirement) && requirement is null)
            {
                await EndAssignmentsAsync(db, timeline, link.Id, term, clock.GetUtcNow(), ct);
            }
        }

        await db.SaveChangesAsync(ct);
        return links.Select(l => GradeSubjectTimeline.Map(timeline, l, periods.GetValueOrDefault(l.Id) ?? [], term, termScoped: true)).ToList();
    }
}
