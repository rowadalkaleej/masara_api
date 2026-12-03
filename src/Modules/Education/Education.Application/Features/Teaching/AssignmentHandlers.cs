using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Scope;
using Configuration.Contracts.Settings;
using Education.Application.Features.Operations;
using Education.Contracts;
using Education.Contracts.Teaching;
using Education.Domain;
using Education.Domain.Calendar;
using Education.Domain.Operations;
using Education.Domain.Teaching;
using Education.Infrastructure.Persistence;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Education.Application.Features.Teaching;

/// <summary>The regular company terms of one academic year, in order: the unit of an assignment's window.</summary>
internal sealed class YearTerms
{
    private YearTerms(Guid yearId, List<AcademicTerm> terms)
    {
        YearId = yearId;
        Terms = terms;
    }

    public Guid YearId { get; }

    public List<AcademicTerm> Terms { get; }

    public static async Task<YearTerms> LoadAsync(EducationDbContext db, Guid yearId, CancellationToken ct) =>
        new(yearId, await db.AcademicTerms.AsNoTracking()
            .Where(t => t.AcademicYearId == yearId && t.BranchId == null && t.Kind == TermKind.Regular)
            .OrderBy(t => t.StartDate).ToListAsync(ct));

    public int IndexOf(Guid id) => Terms.FindIndex(t => t.Id == id);

    /// <summary>The window as term indexes [start, end): a null start is the first term, a null end the year's end.</summary>
    public (int Start, int End) Window(Guid? start, Guid? end) =>
        (start is { } s ? Math.Max(IndexOf(s), 0) : 0, end is { } e && IndexOf(e) is >= 0 and var i ? i : Terms.Count);

    /// <summary>The latest term that has started, otherwise the first; null when the year has no regular terms.</summary>
    public AcademicTerm? Current(DateOnly today) => Terms.LastOrDefault(t => t.StartDate <= today) ?? Terms.FirstOrDefault();

    public bool Covers(TeachingAssignment a, Guid termId)
    {
        int index = IndexOf(termId);
        (int start, int end) = Window(a.StartTermId, a.EndTermId);
        return index >= start && index < end;
    }
}

/// <summary>The checks every new assignment passes (teachers plan T3), in the order the plan lists them; the first
/// failure answers. Also used by the copy to next year.</summary>
internal sealed class AssignmentRules(EducationDbContext db, IScopeContext scope, TeacherReads reads, ISettingsReader settings, TimeProvider clock)
{
    internal sealed record Planned(
        Guid UserId, Guid YearId, AssignmentKind Kind, GradeSubject? GradeSubject, Group? Group, AssignmentRole Role,
        Guid? StartTermId, Guid? EndTermId, List<string> Warnings);

    public DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    public static bool TryParse(string? kind, string? role, out AssignmentKind k, out AssignmentRole r)
    {
        r = AssignmentRole.Lead;
        return Enum.TryParse(kind, true, out k) && Enum.IsDefined(k) && !int.TryParse(kind, out _)
            && (role is null || Enum.TryParse(role, true, out r) && Enum.IsDefined(r) && !int.TryParse(role, out _));
    }

    public async Task<Result<Planned>> CheckAsync(
        Guid branchId, Guid userId, Guid yearId, AssignmentKind kind, Guid? gradeSubjectId, Guid? groupId, AssignmentRole role,
        Guid? startTermId, Guid? endTermId, CancellationToken ct)
    {
        if (kind == AssignmentKind.Subject ? gradeSubjectId is null : groupId is null || gradeSubjectId is not null)
        {
            return EducationErrors.AssignmentInvalid;
        }

        if (!await reads.IsTeacherAsync(branchId, userId, ct))
        {
            return EducationErrors.NotTeacher;
        }

        if (await YearBlockedAsync(branchId, yearId, ct) is { } blocked)
        {
            return blocked;
        }

        YearTerms terms = await YearTerms.LoadAsync(db, yearId, ct);
        if (terms.Terms.Count > 0)
        {
            startTermId ??= terms.Current(Today)!.Id;
        }

        if (startTermId is { } s && terms.IndexOf(s) < 0
            || endTermId is { } e && (terms.IndexOf(e) < 0 || terms.IndexOf(e) <= terms.IndexOf(startTermId!.Value)))
        {
            return EducationErrors.AssignmentTermInvalid;
        }

        GradeSubject? gradeSubject = null;
        Guid? gradeId;
        if (kind == AssignmentKind.Subject)
        {
            gradeSubject = await db.GradeSubjects.AsNoTracking().FirstOrDefaultAsync(g => g.Id == gradeSubjectId && g.CompanyId == scope.CompanyId, ct);
            if (gradeSubject is null)
            {
                return EducationErrors.AssignmentGradeSubjectInvalid;
            }

            if (!await AppliesAsync(gradeSubject, terms, startTermId, endTermId, ct))
            {
                return EducationErrors.AssignmentNotInTerm;
            }

            if (!await IsOfferedAsync(branchId, gradeSubject, yearId, ct))
            {
                return EducationErrors.AssignmentNotOffered;
            }

            gradeId = gradeSubject.GradeId;
        }
        else
        {
            gradeId = null;
        }

        Group? group = null;
        if (groupId is not null)
        {
            group = await db.Groups.AsNoTracking().FirstOrDefaultAsync(
                g => g.Id == groupId && g.BranchId == branchId && g.AcademicYearId == yearId && g.Status != GroupStatus.Closed, ct);
            if (group is null)
            {
                return EducationErrors.AssignmentGroupInvalid;
            }

            if (gradeSubject is not null && group.GradeId != gradeSubject.GradeId)
            {
                return EducationErrors.AssignmentGroupGradeMismatch;
            }

            gradeId ??= group.GradeId;
        }

        List<string> warnings = [];
        if (!await FitsSpecializationAsync(userId, gradeSubject?.SubjectId, gradeId, ct))
        {
            if (await settings.GetEffectiveAsync<bool>(EducationSettings.TeachingRequireSpecialization, SettingScope.ForBranch(scope.CompanyId, branchId), ct))
            {
                return EducationErrors.OutsideSpecialization;
            }

            warnings.Add(EducationErrors.OutsideSpecialization.Code);
        }

        return new Planned(userId, yearId, kind, gradeSubject, group, role, startTermId, endTermId, warnings);
    }

    /// <summary>One lead per slot: the same branch, year, grade subject (or class-teacher slot) and group, where an
    /// assignment for the whole grade (no group) shares the slot of every group, in any overlapping term. Callers hold
    /// <see cref="LockSlotsAsync"/> first.</summary>
    public async Task<bool> LeadTakenAsync(
        Guid branchId, Guid yearId, AssignmentKind kind, Guid? gradeSubjectId, Guid? groupId, Guid? startTermId, Guid? endTermId,
        Guid? exceptId, CancellationToken ct)
    {
        List<TeachingAssignment> leads = await db.TeachingAssignments.AsNoTracking()
            .Where(a => a.BranchId == branchId && a.AcademicYearId == yearId && a.Kind == kind && a.Role == AssignmentRole.Lead && a.Id != exceptId)
            .Where(a => kind == AssignmentKind.Subject
                ? a.GradeSubjectId == gradeSubjectId && (groupId == null || a.GroupId == null || a.GroupId == groupId)
                : a.GroupId == groupId)
            .ToListAsync(ct);
        if (leads.Count == 0)
        {
            return false;
        }

        YearTerms terms = await YearTerms.LoadAsync(db, yearId, ct);
        (int start, int end) = terms.Window(startTermId, endTermId);
        return terms.Terms.Count == 0 || leads.Any(l =>
        {
            (int s, int e) = terms.Window(l.StartTermId, l.EndTermId);
            return s < end && start < e;
        });
    }

    /// <summary>Serializes lead checks of one branch year until the transaction ends.</summary>
    public Task LockSlotsAsync(Guid branchId, Guid yearId, CancellationToken ct)
    {
        long key = BitConverter.ToInt64(branchId.ToByteArray(), 0) ^ BitConverter.ToInt64(yearId.ToByteArray(), 8);
        return db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock({key})", ct);
    }

    public async Task<Error?> YearBlockedAsync(Guid branchId, Guid yearId, CancellationToken ct)
    {
        AcademicYear? year = await db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.Id == yearId && y.CompanyId == scope.CompanyId, ct);
        if (year is null)
        {
            return EducationErrors.YearNotFound;
        }

        bool branchClosed = await db.BranchYears.AnyAsync(b => b.BranchId == branchId && b.AcademicYearId == yearId && b.Status == BranchYearStatus.Closed, ct);
        return branchClosed || year.Status is AcademicYearStatus.Completed or AcademicYearStatus.Archived
            ? EducationErrors.AssignmentYearClosed
            : null;
    }

    private async Task<bool> AppliesAsync(GradeSubject gradeSubject, YearTerms terms, Guid? startTermId, Guid? endTermId, CancellationToken ct)
    {
        if (terms.Terms.Count == 0)
        {
            return gradeSubject.IsActive;
        }

        GradeSubjectTimeline timeline = await GradeSubjectTimeline.LoadAsync(db, scope.CompanyId, ct);
        List<GradeSubjectPeriod> periods = await db.GradeSubjectPeriods.AsNoTracking().Where(p => p.GradeSubjectId == gradeSubject.Id).ToListAsync(ct);
        (int start, int end) = terms.Window(startTermId, endTermId);
        return terms.Terms.Skip(start).Take(end - start).All(t => periods.Any(p => timeline.Covers(p, t.StartDate)));
    }

    /// <summary>Offered when the branch offers the grade subject itself or its grade, for every year or that year.</summary>
    private async Task<bool> IsOfferedAsync(Guid branchId, GradeSubject gradeSubject, Guid yearId, CancellationToken ct) =>
        await Offerings.IsOfferedAsync(db, branchId, OfferingKind.GradeSubject, gradeSubject.Id, yearId, ct)
        || await Offerings.IsOfferedAsync(db, branchId, OfferingKind.Grade, gradeSubject.GradeId, yearId, ct);

    private async Task<bool> FitsSpecializationAsync(Guid userId, Guid? subjectId, Guid? gradeId, CancellationToken ct) =>
        (subjectId is null || await db.TeacherSubjects.AnyAsync(t => t.UserId == userId && t.SubjectId == subjectId, ct))
        && (gradeId is null || await db.TeacherGrades.AnyAsync(t => t.UserId == userId && t.GradeId == gradeId, ct));
}

internal static class AssignmentMapping
{
    public static void Started(EducationDbContext db, TeachingAssignment a, DateTimeOffset now) =>
        db.Outbox().Enqueue(new TeachingAssignmentStarted(
            Guid.CreateVersion7(), now, a.Id, a.UserId, a.BranchId, a.AcademicYearId, a.GradeSubjectId, a.GroupId, a.StartTermId));

    public static void Ended(EducationDbContext db, TeachingAssignment a, bool removed, DateTimeOffset now) =>
        db.Outbox().Enqueue(new TeachingAssignmentEnded(Guid.CreateVersion7(), now, a.Id, a.UserId, a.EndTermId, removed));

    public static async Task<List<TeachingAssignmentItem>> MapAsync(
        EducationDbContext db, IUserDirectory users, IReadOnlyCollection<TeachingAssignment> rows, DateOnly today, CancellationToken ct)
    {
        var people = (await users.GetManyAsync(rows.Select(r => r.UserId).Distinct(), ct)).ToDictionary(u => u.Id);
        Guid[] ends = [.. rows.Where(r => r.EndTermId != null).Select(r => r.EndTermId!.Value).Distinct()];
        Dictionary<Guid, DateOnly> endStarts = await db.AcademicTerms.AsNoTracking().Where(t => ends.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.StartDate, ct);
        return
        [
            .. rows.Select(a => new TeachingAssignmentItem(
                a.Id, a.UserId, people.GetValueOrDefault(a.UserId)?.FullName ?? string.Empty, people.GetValueOrDefault(a.UserId)?.FullNameEn,
                a.AcademicYearId, a.Kind.ToString(), a.GradeSubjectId, a.GradeId, a.SubjectId, a.GroupId, a.Role.ToString(),
                a.StartTermId, a.EndTermId, a.Note, a.EndTermId is not { } e || endStarts.GetValueOrDefault(e) > today, a.Version)),
        ];
    }

    public static async Task<TeachingAssignmentItem> MapAsync(EducationDbContext db, IUserDirectory users, TeachingAssignment row, DateOnly today, CancellationToken ct) =>
        (await MapAsync(db, users, [row], today, ct))[0];
}

internal sealed class ListTeachingAssignmentsHandler(EducationDbContext db, IUserDirectory users, AssignmentRules rules)
    : IQueryHandler<ListTeachingAssignmentsQuery, IReadOnlyList<TeachingAssignmentItem>>
{
    public async Task<Result<IReadOnlyList<TeachingAssignmentItem>>> HandleAsync(ListTeachingAssignmentsQuery query, CancellationToken ct = default)
    {
        IQueryable<TeachingAssignment> rows = db.TeachingAssignments.AsNoTracking().Where(a => a.BranchId == query.BranchId);
        rows = query.AcademicYearId is { } year ? rows.Where(a => a.AcademicYearId == year) : rows;
        rows = query.UserId is { } user ? rows.Where(a => a.UserId == user) : rows;
        rows = query.GradeId is { } grade ? rows.Where(a => a.GradeId == grade) : rows;
        rows = query.SubjectId is { } subject ? rows.Where(a => a.SubjectId == subject) : rows;
        rows = query.GroupId is { } group ? rows.Where(a => a.GroupId == group) : rows;
        if (query.Kind is not null)
        {
            if (!AssignmentRules.TryParse(query.Kind, null, out AssignmentKind kind, out _))
            {
                return EducationErrors.AssignmentInvalid;
            }

            rows = rows.Where(a => a.Kind == kind);
        }

        List<TeachingAssignment> list = await rows.OrderBy(a => a.CreatedAt).ToListAsync(ct);
        if (query.TermId is { } termId)
        {
            Dictionary<Guid, YearTerms> years = [];
            foreach (Guid y in list.Select(a => a.AcademicYearId).Distinct())
            {
                years[y] = await YearTerms.LoadAsync(db, y, ct);
            }

            list = [.. list.Where(a => years[a.AcademicYearId].Covers(a, termId))];
        }

        return await AssignmentMapping.MapAsync(db, users, list, rules.Today, ct);
    }
}

internal sealed class CreateTeachingAssignmentHandler(
    EducationDbContext db, IScopeContext scope, IUserDirectory users, AssignmentRules rules, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<CreateTeachingAssignmentCommand, TeachingAssignmentSaved>
{
    public async Task<Result<TeachingAssignmentSaved>> HandleAsync(CreateTeachingAssignmentCommand command, CancellationToken ct = default)
    {
        TeachingAssignmentInput input = command.Input;
        if (input.UserId is not { } userId || input.AcademicYearId is not { } yearId
            || !AssignmentRules.TryParse(input.Kind, input.Role, out AssignmentKind kind, out AssignmentRole role)
            || input.Note?.Trim().Length > TeachingAssignment.NoteMaxLength)
        {
            return EducationErrors.AssignmentInvalid;
        }

        Result<AssignmentRules.Planned> planned = await rules.CheckAsync(
            command.BranchId, userId, yearId, kind, input.GradeSubjectId, input.GroupId, role, input.StartTermId, input.EndTermId, ct);
        if (planned.IsFailure)
        {
            return planned.Error;
        }

        AssignmentRules.Planned p = planned.Value!;
        await rules.LockSlotsAsync(command.BranchId, yearId, ct);
        if (role == AssignmentRole.Lead
            && await rules.LeadTakenAsync(command.BranchId, yearId, kind, input.GradeSubjectId, input.GroupId, p.StartTermId, p.EndTermId, null, ct))
        {
            return EducationErrors.LeadTaken;
        }

        var assignment = TeachingAssignment.Create(
            scope.CompanyId, userId, command.BranchId, yearId, kind, p.GradeSubject?.Id, p.GradeSubject?.GradeId ?? p.Group?.GradeId,
            p.GradeSubject?.SubjectId, p.Group?.Id, role, p.StartTermId, p.EndTermId, input.Note, clock.GetUtcNow(), currentUser.UserId);
        db.TeachingAssignments.Add(assignment);
        AssignmentMapping.Started(db, assignment, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return new TeachingAssignmentSaved(await AssignmentMapping.MapAsync(db, users, assignment, rules.Today, ct), p.Warnings);
    }
}

internal sealed class UpdateTeachingAssignmentHandler(EducationDbContext db, IUserDirectory users, AssignmentRules rules, TimeProvider clock)
    : ICommandHandler<UpdateTeachingAssignmentCommand, TeachingAssignmentItem>
{
    public async Task<Result<TeachingAssignmentItem>> HandleAsync(UpdateTeachingAssignmentCommand command, CancellationToken ct = default)
    {
        if (await db.TeachingAssignments.FirstOrDefaultAsync(a => a.Id == command.Id && a.BranchId == command.BranchId, ct) is not { } assignment)
        {
            return EducationErrors.AssignmentNotFound;
        }

        if (command.ExpectedVersion is { } v && v != assignment.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        if (!AssignmentRules.TryParse(assignment.Kind.ToString(), command.Role ?? assignment.Role.ToString(), out _, out AssignmentRole role)
            || command.Note?.Trim().Length > TeachingAssignment.NoteMaxLength)
        {
            return EducationErrors.AssignmentInvalid;
        }

        if (await rules.YearBlockedAsync(command.BranchId, assignment.AcademicYearId, ct) is { } blocked)
        {
            return blocked;
        }

        YearTerms terms = await YearTerms.LoadAsync(db, assignment.AcademicYearId, ct);
        if (command.EndTermId is { } end && (terms.IndexOf(end) < 0 || terms.IndexOf(end) <= terms.Window(assignment.StartTermId, null).Start))
        {
            return EducationErrors.AssignmentTermInvalid;
        }

        await rules.LockSlotsAsync(command.BranchId, assignment.AcademicYearId, ct);
        if (role == AssignmentRole.Lead && await rules.LeadTakenAsync(command.BranchId, assignment.AcademicYearId, assignment.Kind,
                assignment.GradeSubjectId, assignment.GroupId, assignment.StartTermId, command.EndTermId, assignment.Id, ct))
        {
            return EducationErrors.LeadTaken;
        }

        bool endChanged = assignment.EndTermId != command.EndTermId;
        assignment.Update(role, command.Note);
        assignment.EndAt(command.EndTermId);
        if (endChanged)
        {
            AssignmentMapping.Ended(db, assignment, removed: false, clock.GetUtcNow());
        }

        await db.SaveChangesAsync(ct);
        return await AssignmentMapping.MapAsync(db, users, assignment, rules.Today, ct);
    }
}

internal sealed class EndTeachingAssignmentHandler(EducationDbContext db, IUserDirectory users, AssignmentRules rules, TimeProvider clock)
    : ICommandHandler<EndTeachingAssignmentCommand, EndTeachingAssignmentResult>
{
    public async Task<Result<EndTeachingAssignmentResult>> HandleAsync(EndTeachingAssignmentCommand command, CancellationToken ct = default)
    {
        if (await db.TeachingAssignments.FirstOrDefaultAsync(a => a.Id == command.Id && a.BranchId == command.BranchId, ct) is not { } assignment)
        {
            return EducationErrors.AssignmentNotFound;
        }

        if (await rules.YearBlockedAsync(command.BranchId, assignment.AcademicYearId, ct) is { } blocked)
        {
            return blocked;
        }

        YearTerms terms = await YearTerms.LoadAsync(db, assignment.AcademicYearId, ct);
        int at = terms.IndexOf(command.TermId);
        (int start, int end) = terms.Window(assignment.StartTermId, assignment.EndTermId);
        if (at < start || at >= end)
        {
            return EducationErrors.AssignmentTermInvalid;
        }

        if (at == start)
        {
            db.TeachingAssignments.Remove(assignment);
            AssignmentMapping.Ended(db, assignment, removed: true, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            return new EndTeachingAssignmentResult(true, null);
        }

        assignment.EndAt(command.TermId);
        AssignmentMapping.Ended(db, assignment, removed: false, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return new EndTeachingAssignmentResult(false, await AssignmentMapping.MapAsync(db, users, assignment, rules.Today, ct));
    }
}

internal sealed class DeleteTeachingAssignmentHandler(EducationDbContext db, AssignmentRules rules, TimeProvider clock) : ICommandHandler<DeleteTeachingAssignmentCommand>
{
    public async Task<Result> HandleAsync(DeleteTeachingAssignmentCommand command, CancellationToken ct = default)
    {
        if (await db.TeachingAssignments.FirstOrDefaultAsync(a => a.Id == command.Id && a.BranchId == command.BranchId, ct) is not { } assignment)
        {
            return EducationErrors.AssignmentNotFound;
        }

        YearTerms terms = await YearTerms.LoadAsync(db, assignment.AcademicYearId, ct);
        AcademicTerm? first = terms.Terms.ElementAtOrDefault(terms.Window(assignment.StartTermId, null).Start);
        if (first is not null && first.EndDate < rules.Today)
        {
            return EducationErrors.AssignmentStarted;
        }

        db.TeachingAssignments.Remove(assignment);
        AssignmentMapping.Ended(db, assignment, removed: true, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class CopyTeachingAssignmentsHandler(
    EducationDbContext db, IScopeContext scope, AssignmentRules rules, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<CopyTeachingAssignmentsCommand, CopyTeachingAssignmentsResult>
{
    public async Task<Result<CopyTeachingAssignmentsResult>> HandleAsync(CopyTeachingAssignmentsCommand command, CancellationToken ct = default)
    {
        if (command.FromAcademicYearId == command.ToAcademicYearId)
        {
            return EducationErrors.AssignmentTermInvalid;
        }

        if (await rules.YearBlockedAsync(command.BranchId, command.ToAcademicYearId, ct) is { } blocked)
        {
            return blocked;
        }

        IQueryable<TeachingAssignment> source = db.TeachingAssignments.AsNoTracking()
            .Where(a => a.BranchId == command.BranchId && a.AcademicYearId == command.FromAcademicYearId);
        source = command.Ids is { Count: > 0 } ids ? source.Where(a => ids.Contains(a.Id)) : source.Where(a => a.EndTermId == null);
        List<TeachingAssignment> rows = await source.OrderBy(a => a.Role).ThenBy(a => a.CreatedAt).ToListAsync(ct);

        Guid[] groupIds = [.. rows.Where(r => r.GroupId != null).Select(r => r.GroupId!.Value)];
        Dictionary<Guid, string> codes = await db.Groups.AsNoTracking().Where(g => groupIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Code, ct);
        Dictionary<string, Guid> targetGroups = await db.Groups.AsNoTracking()
            .Where(g => g.BranchId == command.BranchId && g.AcademicYearId == command.ToAcademicYearId && g.Status != GroupStatus.Closed)
            .ToDictionaryAsync(g => g.Code, g => g.Id, StringComparer.OrdinalIgnoreCase, ct);
        Guid? firstTerm = (await YearTerms.LoadAsync(db, command.ToAcademicYearId, ct)).Terms.FirstOrDefault()?.Id;

        await rules.LockSlotsAsync(command.BranchId, command.ToAcademicYearId, ct);
        int created = 0;
        List<CopyTeachingAssignmentSkip> skipped = [];
        foreach (TeachingAssignment a in rows)
        {
            Guid? group = null;
            if (a.GroupId is { } g && (!codes.TryGetValue(g, out string? code) || !targetGroups.TryGetValue(code, out Guid target)))
            {
                skipped.Add(new(a.Id, EducationErrors.AssignmentGroupInvalid.Code));
                continue;
            }
            else if (a.GroupId is { } g2)
            {
                group = targetGroups[codes[g2]];
            }

            Result<AssignmentRules.Planned> planned = await rules.CheckAsync(
                command.BranchId, a.UserId, command.ToAcademicYearId, a.Kind, a.GradeSubjectId, group, a.Role, firstTerm, null, ct);
            if (planned.IsFailure)
            {
                skipped.Add(new(a.Id, planned.Error.Code));
                continue;
            }

            if (a.Role == AssignmentRole.Lead
                && await rules.LeadTakenAsync(command.BranchId, command.ToAcademicYearId, a.Kind, a.GradeSubjectId, group, firstTerm, null, null, ct))
            {
                skipped.Add(new(a.Id, EducationErrors.LeadTaken.Code));
                continue;
            }

            var copy = TeachingAssignment.Create(
                scope.CompanyId, a.UserId, command.BranchId, command.ToAcademicYearId, a.Kind, a.GradeSubjectId, a.GradeId, a.SubjectId, group,
                a.Role, firstTerm, null, a.Note, clock.GetUtcNow(), currentUser.UserId);
            db.TeachingAssignments.Add(copy);
            AssignmentMapping.Started(db, copy, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            created++;
        }

        return new CopyTeachingAssignmentsResult(created, skipped);
    }
}

internal sealed class GetTeachingCoverageHandler(EducationDbContext db, IScopeContext scope, IUserDirectory users, AssignmentRules rules)
    : IQueryHandler<GetTeachingCoverageQuery, TeachingCoverage>
{
    public async Task<Result<TeachingCoverage>> HandleAsync(GetTeachingCoverageQuery query, CancellationToken ct = default)
    {
        Guid? yearId = query.AcademicYearId ?? await db.BranchYears.AsNoTracking()
            .Where(b => b.BranchId == query.BranchId && b.Status == BranchYearStatus.Current).Select(b => (Guid?)b.AcademicYearId).FirstOrDefaultAsync(ct);
        if (yearId is not { } year || !await db.AcademicYears.AnyAsync(y => y.Id == year && y.CompanyId == scope.CompanyId, ct))
        {
            return EducationErrors.YearNotFound;
        }

        YearTerms terms = await YearTerms.LoadAsync(db, year, ct);
        Guid? termId = query.TermId ?? terms.Current(rules.Today)?.Id;
        if (termId is { } t && terms.IndexOf(t) < 0)
        {
            return EducationErrors.AssignmentTermInvalid;
        }

        AcademicTerm? term = termId is { } id ? terms.Terms[terms.IndexOf(id)] : null;

        // Grade subjects in force in the term (or active, without terms) and offered by the branch for the year.
        GradeSubjectTimeline timeline = await GradeSubjectTimeline.LoadAsync(db, scope.CompanyId, ct);
        IQueryable<GradeSubject> gsQuery = db.GradeSubjects.AsNoTracking().Where(g => g.CompanyId == scope.CompanyId);
        gsQuery = query.ProgramId is { } program ? gsQuery.Where(g => g.ProgramId == program) : gsQuery;
        List<GradeSubject> gradeSubjects = await gsQuery.ToListAsync(ct);
        Guid[] gsIds = [.. gradeSubjects.Select(g => g.Id)];
        ILookup<Guid, GradeSubjectPeriod> periods = (await db.GradeSubjectPeriods.AsNoTracking().Where(p => gsIds.Contains(p.GradeSubjectId)).ToListAsync(ct))
            .ToLookup(p => p.GradeSubjectId);
        List<BranchOffering> offerings = await db.Offerings.AsNoTracking()
            .Where(o => o.BranchId == query.BranchId && (o.Kind == OfferingKind.GradeSubject || o.Kind == OfferingKind.Grade)
                && o.Status != SelectionStatus.Discontinued && (o.AcademicYearId == null || o.AcademicYearId == year))
            .ToListAsync(ct);
        HashSet<Guid> offered = [.. offerings.Select(o => o.DefinitionId)];
        List<GradeSubject> inForce =
        [
            .. gradeSubjects.Where(g => (offered.Contains(g.Id) || offered.Contains(g.GradeId))
                && (term is null ? g.IsActive : periods[g.Id].Any(p => timeline.Covers(p, term.StartDate)))),
        ];

        List<Group> groups = await db.Groups.AsNoTracking()
            .Where(g => g.BranchId == query.BranchId && g.AcademicYearId == year && g.Status != GroupStatus.Closed)
            .OrderBy(g => g.Code).ToListAsync(ct);
        List<TeachingAssignment> assignments = await db.TeachingAssignments.AsNoTracking()
            .Where(a => a.BranchId == query.BranchId && a.AcademicYearId == year).ToListAsync(ct);
        if (termId is { } covering)
        {
            assignments = [.. assignments.Where(a => terms.Covers(a, covering))];
        }

        var people = (await users.GetManyAsync(assignments.Select(a => a.UserId).Distinct(), ct)).ToDictionary(u => u.Id);
        IReadOnlySet<Guid> stillTeachers = await users.FilterBranchHoldersAsync(
            query.BranchId, EducationPermissions.TeachingAssignable, assignments.Select(a => a.UserId).Distinct(), ct);
        CoverageTeacher Teacher(TeachingAssignment a) => new(
            a.Id, a.UserId, people.GetValueOrDefault(a.UserId)?.FullName ?? string.Empty, people.GetValueOrDefault(a.UserId)?.FullNameEn,
            stillTeachers.Contains(a.UserId));
        CoverageRow Row(AssignmentKind kind, Guid? gsId, Guid? gradeId, Guid? subjectId, Guid? groupId, IEnumerable<TeachingAssignment> matching)
        {
            List<TeachingAssignment> list = [.. matching];
            TeachingAssignment? lead = list.FirstOrDefault(a => a.Role == AssignmentRole.Lead && a.GroupId == groupId)
                ?? list.FirstOrDefault(a => a.Role == AssignmentRole.Lead);
            return new CoverageRow(kind.ToString(), gsId, gradeId, subjectId, groupId, lead is null ? null : Teacher(lead),
                [.. list.Where(a => a.Role == AssignmentRole.CoTeacher).Select(Teacher)]);
        }

        List<CoverageRow> rows = [];
        foreach (GradeSubject gs in inForce.OrderBy(g => g.GradeId).ThenBy(g => g.SubjectId))
        {
            List<Group> ofGrade = [.. groups.Where(g => g.GradeId == gs.GradeId)];
            IEnumerable<TeachingAssignment> ofGs = assignments.Where(a => a.Kind == AssignmentKind.Subject && a.GradeSubjectId == gs.Id);
            if (ofGrade.Count == 0)
            {
                rows.Add(Row(AssignmentKind.Subject, gs.Id, gs.GradeId, gs.SubjectId, null, ofGs));
                continue;
            }

            rows.AddRange(ofGrade.Select(g => Row(AssignmentKind.Subject, gs.Id, gs.GradeId, gs.SubjectId, g.Id, ofGs.Where(a => a.GroupId == null || a.GroupId == g.Id))));
        }

        rows.AddRange(groups.Select(g => Row(AssignmentKind.ClassTeacher, null, g.GradeId, null, g.Id,
            assignments.Where(a => a.Kind == AssignmentKind.ClassTeacher && a.GroupId == g.Id))));
        return new TeachingCoverage(year, termId, rows.Count(r => r.Lead is null), rows);
    }
}
