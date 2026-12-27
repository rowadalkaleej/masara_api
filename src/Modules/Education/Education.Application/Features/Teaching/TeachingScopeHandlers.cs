using BuildingBlocks;
using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Configuration.Contracts;
using Configuration.Contracts.Settings;
using Education.Contracts.Teaching;
using Education.Domain.Calendar;
using Education.Domain.Teaching;
using Education.Infrastructure;
using Education.Infrastructure.Persistence;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Education.Application.Features.Teaching;

/// <summary>Teachers plan T4: the contracts other modules read, "My teaching", and the reaction to a deactivated user.</summary>
internal sealed class TeacherDirectory(EducationDbContext db, ISettingsReader settings, TimeProvider clock) : ITeacherDirectory
{
    private static readonly string DefaultTimeZone =
        new ConfigurationSettings().GetDefinitions().Single(d => d.Key == ConfigurationSettings.TimeZone).DefaultValue.GetString()!;

    public async Task<IReadOnlyList<TeacherSpecializationSummary>> GetSpecializationsAsync(IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. userIds.Distinct()];
        List<TeacherSubject> subjects = await db.TeacherSubjects.AsNoTracking().Where(t => ids.Contains(t.UserId)).ToListAsync(ct);
        List<TeacherGrade> grades = await db.TeacherGrades.AsNoTracking().Where(t => ids.Contains(t.UserId)).ToListAsync(ct);
        List<TeacherSpecialization> specializations = await db.TeacherSpecializations.AsNoTracking().Where(t => ids.Contains(t.UserId)).ToListAsync(ct);
        return
        [
            .. ids.Select(id => new TeacherSpecializationSummary(
                id,
                subjects.FirstOrDefault(s => s.UserId == id && s.IsPrimary)?.SubjectId,
                [.. subjects.Where(s => s.UserId == id).Select(s => s.SubjectId)],
                [.. grades.Where(g => g.UserId == id).Select(g => g.GradeId)],
                [.. specializations.Where(s => s.UserId == id).Select(s => s.SpecializationId)])),
        ];
    }

    public async Task<IReadOnlyList<TeachingAssignmentRef>> GetAssignmentsAsync(Guid userId, Guid? termId, CancellationToken ct = default) =>
        await CoveringAsync(db.TeachingAssignments.AsNoTracking().Where(a => a.UserId == userId), termId, ct);

    public async Task<IReadOnlyList<TeachingAssignmentRef>> GetTeachersOfAsync(
        Guid branchId, Guid gradeSubjectId, Guid? groupId, Guid termId, CancellationToken ct = default) =>
        await CoveringAsync(db.TeachingAssignments.AsNoTracking()
            .Where(a => a.BranchId == branchId && a.GradeSubjectId == gradeSubjectId && (a.GroupId == null || groupId == null || a.GroupId == groupId)), termId, ct);

    public async Task<IReadOnlyList<GroupTeacher>> GetTeachersOfGroupsAsync(IReadOnlyCollection<TaughtGroup> groups, CancellationToken ct = default)
    {
        if (groups.Count == 0 || await CurrentYear.GetAsync(db, ct) is not { } year)
        {
            return [];
        }

        Guid[] ids = [.. groups.Select(g => g.GroupId).Distinct()];
        Guid[] grades = [.. groups.Select(g => g.GradeId).Distinct()];
        Dictionary<Guid, Guid> branches = await db.Groups.AsNoTracking().Where(g => ids.Contains(g.Id) && g.AcademicYearId == year)
            .ToDictionaryAsync(g => g.Id, g => g.BranchId, ct);

        // A term can have begun in one branch and not yet in another.
        YearTerms terms = await YearTerms.LoadAsync(db, year, ct);
        Dictionary<Guid, Guid> current = [];
        foreach (Guid branch in branches.Values.Distinct())
        {
            if (terms.Current(await TodayInAsync(branch, ct)) is { } term)
            {
                current.Add(branch, term.Id);
            }
        }

        Guid[] branchIds = [.. current.Keys];
        List<TeachingAssignment> assignments = await db.TeachingAssignments.AsNoTracking()
            .Where(a => a.AcademicYearId == year && branchIds.Contains(a.BranchId)
                && (a.GroupId == null ? a.GradeId != null && grades.Contains(a.GradeId.Value) : ids.Contains(a.GroupId.Value)))
            .OrderBy(a => a.CreatedAt).ToListAsync(ct);
        assignments.RemoveAll(a => !terms.Covers(a, current[a.BranchId]));
        return
        [
            .. groups.Distinct().Where(g => branches.ContainsKey(g.GroupId)).SelectMany(g => assignments
                .Where(a => a.BranchId == branches[g.GroupId] && (a.GroupId is { } group ? group == g.GroupId : a.GradeId == g.GradeId))
                .Select(a => a.UserId).Distinct().Select(user => new GroupTeacher(g, user))),
        ];
    }

    /// <summary>The date on the clock of the branch. A stored time zone that this host does not know gives the default of the setting.</summary>
    private async Task<DateOnly> TodayInAsync(Guid branchId, CancellationToken ct)
    {
        string id = await settings.GetEffectiveAsync<string>(ConfigurationSettings.TimeZone, SettingScope.ForBranch(branchId), ct);
        TimeZoneInfo zone = TimeZoneInfo.TryFindSystemTimeZoneById(id, out TimeZoneInfo? known) ? known : TimeZoneInfo.FindSystemTimeZoneById(DefaultTimeZone);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime);
    }

    private async Task<List<TeachingAssignmentRef>> CoveringAsync(IQueryable<TeachingAssignment> query, Guid? termId, CancellationToken ct)
    {
        List<TeachingAssignment> rows = await query.OrderBy(a => a.CreatedAt).ToListAsync(ct);
        if (termId is { } term)
        {
            rows = await TeachingTerms.CoveringAsync(db, rows, term, ct);
        }

        return [.. rows.Select(Ref)];
    }

    internal static TeachingAssignmentRef Ref(TeachingAssignment a) => new(
        a.Id, a.UserId, a.BranchId, a.AcademicYearId, a.Kind.ToString(), a.GradeSubjectId, a.GradeId, a.SubjectId, a.GroupId, a.Role.ToString(),
        a.StartTermId, a.EndTermId);
}

internal static class TeachingTerms
{
    public static async Task<List<TeachingAssignment>> CoveringAsync(EducationDbContext db, List<TeachingAssignment> rows, Guid termId, CancellationToken ct)
    {
        Dictionary<Guid, YearTerms> years = [];
        foreach (Guid y in rows.Select(a => a.AcademicYearId).Distinct())
        {
            years[y] = await YearTerms.LoadAsync(db, y, ct);
        }

        return [.. rows.Where(a => years[a.AcademicYearId].Covers(a, termId))];
    }

    /// <summary>Running today: started (its first term has begun) and not ended by a term that has begun.</summary>
    public static async Task<List<TeachingAssignment>> RunningAsync(EducationDbContext db, List<TeachingAssignment> rows, DateOnly today, CancellationToken ct)
    {
        Guid[] termIds = [.. rows.SelectMany(a => new[] { a.StartTermId, a.EndTermId }).Where(t => t != null).Select(t => t!.Value).Distinct()];
        Dictionary<Guid, DateOnly> starts = await db.AcademicTerms.AsNoTracking().Where(t => termIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.StartDate, ct);
        return
        [
            .. rows.Where(a => (a.StartTermId is not { } s || starts.GetValueOrDefault(s) <= today)
                && (a.EndTermId is not { } e || starts.GetValueOrDefault(e) > today)),
        ];
    }
}

internal sealed class TeachingScopeService(EducationDbContext db, ICurrentUser currentUser, TimeProvider clock) : ITeachingScope
{
    public async Task<TeachingScope> GetCurrentAsync(Guid branchId, Guid? termId, CancellationToken ct = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return TeachingScope.Empty;
        }

        List<TeachingAssignment> rows = await db.TeachingAssignments.AsNoTracking().Where(a => a.BranchId == branchId && a.UserId == userId).ToListAsync(ct);
        rows = termId is { } term
            ? await TeachingTerms.CoveringAsync(db, rows, term, ct)
            : await TeachingTerms.RunningAsync(db, rows, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), ct);
        return new TeachingScope(
            [.. rows.Where(a => a.GradeSubjectId != null).Select(a => a.GradeSubjectId!.Value).Distinct()],
            [.. rows.Where(a => a.GradeId != null).Select(a => a.GradeId!.Value).Distinct()],
            [.. rows.Where(a => a.SubjectId != null).Select(a => a.SubjectId!.Value).Distinct()],
            [.. rows.Where(a => a.GroupId != null).Select(a => a.GroupId!.Value).Distinct()]);
    }
}

internal sealed class GetMyTeachingHandler(EducationDbContext db, TeacherReads reads, IUserDirectory users, ICurrentUser currentUser, AssignmentRules rules)
    : IQueryHandler<GetMyTeachingQuery, MyTeaching>
{
    public async Task<Result<MyTeaching>> HandleAsync(GetMyTeachingQuery query, CancellationToken ct = default)
    {
        Guid userId = currentUser.UserId!.Value;
        Guid? yearId = query.AcademicYearId ?? await CurrentYear.GetAsync(db, ct);
        Guid? termId = query.TermId;
        List<TeachingAssignment> rows = await db.TeachingAssignments.AsNoTracking()
            .Where(a => a.BranchId == query.BranchId && a.UserId == userId && (yearId == null || a.AcademicYearId == yearId))
            .OrderBy(a => a.CreatedAt).ToListAsync(ct);
        if (yearId is { } year)
        {
            YearTerms terms = await YearTerms.LoadAsync(db, year, ct);
            termId ??= terms.Current(rules.Today)?.Id;
            if (termId is { } t)
            {
                if (terms.IndexOf(t) < 0)
                {
                    return Domain.EducationErrors.AssignmentTermInvalid;
                }

                rows = [.. rows.Where(a => terms.Covers(a, t))];
            }
        }

        TeacherReads.Links links = await reads.LinksAsync([userId], ct);
        return new MyTeaching(query.BranchId, yearId, termId, links.SubjectsOf(userId), links.GradesOf(userId),
            await AssignmentMapping.MapAsync(db, users, rows, rules.Today, ct));
    }
}

/// <summary>A deactivated user stops teaching (teachers plan T4): every running assignment ends from the current term
/// of its year; one that has not started yet, or starts in the current term, is removed. Audited with no actor.</summary>
internal sealed class UserDeactivatedTeachingHandler(EducationDbContext db, TimeProvider clock) : IIntegrationEventHandler<UserDeactivated>
{
    public async Task HandleAsync(UserDeactivated @event, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        List<TeachingAssignment> rows = await db.TeachingAssignments.Where(a => a.UserId == @event.UserId).ToListAsync(ct);
        foreach (IGrouping<Guid, TeachingAssignment> year in rows.GroupBy(a => a.AcademicYearId))
        {
            YearTerms terms = await YearTerms.LoadAsync(db, year.Key, ct);
            AcademicTerm? current = terms.Terms.LastOrDefault(t => t.StartDate <= today);
            int at = current is null ? 0 : terms.IndexOf(current.Id);
            if (terms.Terms.Count > 0 && terms.Terms[^1].EndDate < today)
            {
                continue; // a finished year keeps its history as it is
            }

            foreach (TeachingAssignment a in year)
            {
                (int start, int end) = terms.Window(a.StartTermId, a.EndTermId);
                if (end <= at && current is not null)
                {
                    continue; // already ended
                }

                if (start >= at || terms.Terms.Count == 0)
                {
                    db.TeachingAssignments.Remove(a);
                    db.Outbox().Enqueue(new TeachingAssignmentEnded(Guid.CreateVersion7(), clock.GetUtcNow(), a.Id, a.UserId, current?.Id, Removed: true));
                }
                else
                {
                    a.EndAt(current!.Id);
                    db.Outbox().Enqueue(new TeachingAssignmentEnded(Guid.CreateVersion7(), clock.GetUtcNow(), a.Id, a.UserId, current.Id, Removed: false));
                }
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
