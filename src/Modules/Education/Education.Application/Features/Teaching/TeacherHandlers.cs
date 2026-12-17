using BuildingBlocks;
using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Pagination;
using Education.Contracts;
using Education.Contracts.Teaching;
using Education.Domain;
using Education.Domain.Teaching;
using Education.Infrastructure.Persistence;
using Identity.Contracts.Access;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Education.Application.Features.Teaching;

/// <summary>Reads shared by the teacher handlers: who the teachers of a branch are (Identity) and their links (here).</summary>
internal sealed class TeacherReads(EducationDbContext db, IUserDirectory users, IDefinitionDirectory definitions)
{
    /// <summary>Upper bound of teachers read for one branch list; schools have far fewer.</summary>
    private const int MaxTeachers = 2000;

    public async Task<List<UserSummary>> TeachersOfBranchAsync(Guid branchId, CancellationToken ct)
    {
        List<UserSummary> all = [];
        for (int page = 1; all.Count < MaxTeachers; page++)
        {
            PageResponse<UserSummary> batch = await users.SearchBranchHoldersAsync(branchId, EducationPermissions.TeachingAssignable, null, page, 100, ct);
            all.AddRange(batch.Items);
            if (batch.Items.Count < 100)
            {
                break;
            }
        }

        return all;
    }

    public async Task<bool> IsTeacherAsync(Guid branchId, Guid userId, CancellationToken ct) =>
        (await users.FilterBranchHoldersAsync(branchId, EducationPermissions.TeachingAssignable, [userId], ct)).Count == 1;

    public async Task<Links> LinksAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct)
    {
        List<TeacherSubject> subjects = await db.TeacherSubjects.AsNoTracking().Where(t => userIds.Contains(t.UserId)).ToListAsync(ct);
        List<TeacherGrade> grades = await db.TeacherGrades.AsNoTracking().Where(t => userIds.Contains(t.UserId)).ToListAsync(ct);
        List<TeacherSpecialization> specializations = await db.TeacherSpecializations.AsNoTracking().Where(t => userIds.Contains(t.UserId)).ToListAsync(ct);
        List<TeacherDiagnosis> diagnoses = await db.TeacherDiagnoses.AsNoTracking().Where(t => userIds.Contains(t.UserId)).ToListAsync(ct);
        Guid[] ids =
        [
            .. subjects.Select(s => s.SubjectId), .. grades.Select(g => g.GradeId), .. specializations.Select(s => s.SpecializationId),
            .. diagnoses.Select(d => d.DiagnosisId),
        ];
        var refs = (await definitions.GetManyAsync(ids.Distinct(), ct))
            .ToDictionary(d => d.Id, d => new TeacherRef(d.Id, d.Code, d.NameAr, d.NameEn, d.IsEffectivelyActive));
        return new Links(subjects, grades, specializations, diagnoses, refs);
    }

    public async Task<TeacherDetails> DetailsAsync(UserSummary user, CancellationToken ct, string? temporaryPassword = null)
    {
        Links links = await LinksAsync([user.Id], ct);
        IReadOnlySet<Guid> branches = await users.GetBranchesHoldingAsync(user.Id, EducationPermissions.TeachingAssignable, ct);
        return new TeacherDetails(
            user.Id, user.FullName, user.FullNameEn, user.Email, user.EmployeeCode, user.IsActive,
            links.PrimarySubject(user.Id), links.SubjectsOf(user.Id), links.GradesOf(user.Id), links.SpecializationsOf(user.Id), links.DiagnosesOf(user.Id),
            [.. branches], temporaryPassword);
    }

    internal sealed record Links(
        List<TeacherSubject> Subjects, List<TeacherGrade> Grades, List<TeacherSpecialization> Specializations, List<TeacherDiagnosis> Diagnoses,
        Dictionary<Guid, TeacherRef> Refs)
    {
        public Guid? PrimarySubject(Guid userId) => Subjects.FirstOrDefault(s => s.UserId == userId && s.IsPrimary)?.SubjectId;

        public IReadOnlyList<TeacherRef> SubjectsOf(Guid userId) =>
            Order(Subjects.Where(s => s.UserId == userId).OrderByDescending(s => s.IsPrimary).Select(s => s.SubjectId));

        public IReadOnlyList<TeacherRef> GradesOf(Guid userId) => Order(Grades.Where(g => g.UserId == userId).Select(g => g.GradeId));

        public IReadOnlyList<TeacherRef> SpecializationsOf(Guid userId) =>
            Order(Specializations.Where(s => s.UserId == userId).Select(s => s.SpecializationId));

        public IReadOnlyList<TeacherRef> DiagnosesOf(Guid userId) => Order(Diagnoses.Where(d => d.UserId == userId).Select(d => d.DiagnosisId));

        private List<TeacherRef> Order(IEnumerable<Guid> ids) => [.. ids.Where(Refs.ContainsKey).Select(id => Refs[id])];
    }
}

/// <summary>Checks a specialization input: subjects, grades and specializations active Education definitions,
/// diagnoses Active ones of the Diagnosis module (a Draft cannot be chosen, D5), the main subject among the subjects.
/// A link the teacher already has stays even when it became inactive. Returns the cleaned sets.</summary>
internal static class SpecializationRules
{
    internal sealed record Clean(Guid[] Subjects, Guid? Primary, Guid[] Grades, Guid[] Specializations, Guid[] Diagnoses);

    public static async Task<Result<Clean>> CheckAsync(
        IDefinitionDirectory definitions, TeacherSpecializationInput input, bool requireBoth, IReadOnlyCollection<Guid> currentDiagnoses, CancellationToken ct)
    {
        Guid[] subjects = [.. (input.SubjectIds ?? []).Distinct()];
        Guid[] grades = [.. (input.GradeIds ?? []).Distinct()];
        Guid[] specializations = [.. (input.SpecializationIds ?? []).Distinct()];
        Guid[] diagnoses = [.. (input.DiagnosisIds ?? []).Distinct()];
        if (requireBoth && (subjects.Length == 0 || grades.Length == 0))
        {
            return EducationErrors.SpecializationRequired;
        }

        Guid? primary = input.PrimarySubjectId ?? (subjects.Length == 1 ? subjects[0] : null);
        if (primary is { } p && !subjects.Contains(p))
        {
            return EducationErrors.PrimarySubjectInvalid;
        }

        var found = (await definitions.GetManyAsync([.. subjects, .. grades, .. specializations, .. diagnoses], ct))
            .ToDictionary(d => d.Id);
        bool Ok(Guid id, string type) => found.TryGetValue(id, out DefinitionSummary? d) && d.Type == type && d.IsEffectivelyActive;
        if (!subjects.All(id => Ok(id, EducationDefinitions.Subject)))
        {
            return EducationErrors.SubjectInvalid;
        }

        if (!grades.All(id => Ok(id, EducationDefinitions.Grade)))
        {
            return EducationErrors.GradeInvalid;
        }

        if (!specializations.All(id => Ok(id, EducationDefinitions.Specialization)))
        {
            return EducationErrors.ProfessionalSpecializationInvalid;
        }

        bool Kept(Guid id) => currentDiagnoses.Contains(id) && found.TryGetValue(id, out DefinitionSummary? d) && d.Type == EducationDefinitions.Diagnosis;
        return diagnoses.All(id => Ok(id, EducationDefinitions.Diagnosis) || Kept(id))
            ? new Clean(subjects, primary, grades, specializations, diagnoses)
            : EducationErrors.TeacherDiagnosisInvalid;
    }

    /// <summary>Replaces the teacher's links with <paramref name="clean"/>: removed rows are deleted and added rows
    /// inserted, so each change is one audit row. Links that stay keep their original date.</summary>
    public static async Task ApplyAsync(EducationDbContext db, Guid userId, Clean clean, Guid? by, DateTimeOffset now, CancellationToken ct)
    {
        List<TeacherSubject> subjects = await db.TeacherSubjects.Where(t => t.UserId == userId).ToListAsync(ct);
        db.TeacherSubjects.RemoveRange(subjects.Where(s => !clean.Subjects.Contains(s.SubjectId)));
        foreach (TeacherSubject kept in subjects.Where(s => clean.Subjects.Contains(s.SubjectId)))
        {
            kept.IsPrimary = kept.SubjectId == clean.Primary;
        }

        db.TeacherSubjects.AddRange(clean.Subjects.Where(id => subjects.All(s => s.SubjectId != id))
            .Select(id => new TeacherSubject { UserId = userId, SubjectId = id, IsPrimary = id == clean.Primary, AddedAt = now, AddedBy = by }));

        List<TeacherGrade> grades = await db.TeacherGrades.Where(t => t.UserId == userId).ToListAsync(ct);
        db.TeacherGrades.RemoveRange(grades.Where(g => !clean.Grades.Contains(g.GradeId)));
        db.TeacherGrades.AddRange(clean.Grades.Where(id => grades.All(g => g.GradeId != id))
            .Select(id => new TeacherGrade { UserId = userId, GradeId = id, AddedAt = now, AddedBy = by }));

        List<TeacherSpecialization> specializations = await db.TeacherSpecializations.Where(t => t.UserId == userId).ToListAsync(ct);
        db.TeacherSpecializations.RemoveRange(specializations.Where(s => !clean.Specializations.Contains(s.SpecializationId)));
        db.TeacherSpecializations.AddRange(clean.Specializations.Where(id => specializations.All(s => s.SpecializationId != id))
            .Select(id => new TeacherSpecialization { UserId = userId, SpecializationId = id }));

        List<TeacherDiagnosis> diagnoses = await db.TeacherDiagnoses.Where(t => t.UserId == userId).ToListAsync(ct);
        db.TeacherDiagnoses.RemoveRange(diagnoses.Where(d => !clean.Diagnoses.Contains(d.DiagnosisId)));
        db.TeacherDiagnoses.AddRange(clean.Diagnoses.Where(id => diagnoses.All(d => d.DiagnosisId != id))
            .Select(id => new TeacherDiagnosis { UserId = userId, DiagnosisId = id, AddedAt = now, AddedBy = by }));
    }
}

internal sealed class ListTeachersHandler(TeacherReads reads, TeachingCounts counts) : IQueryHandler<ListTeachersQuery, PageResponse<TeacherItem>>
{
    public async Task<Result<PageResponse<TeacherItem>>> HandleAsync(ListTeachersQuery query, CancellationToken ct = default)
    {
        List<UserSummary> teachers = await reads.TeachersOfBranchAsync(query.BranchId, ct);
        TeacherReads.Links links = await reads.LinksAsync([.. teachers.Select(t => t.Id)], ct);
        IEnumerable<UserSummary> rows = teachers;
        if (query.SubjectId is { } subject)
        {
            rows = rows.Where(t => links.Subjects.Any(s => s.UserId == t.Id && s.SubjectId == subject));
        }

        if (query.GradeId is { } grade)
        {
            rows = rows.Where(t => links.Grades.Any(g => g.UserId == t.Id && g.GradeId == grade));
        }

        if (query.DiagnosisId is { } diagnosis)
        {
            rows = rows.Where(t => links.Diagnoses.Any(d => d.UserId == t.Id && d.DiagnosisId == diagnosis));
        }

        if (query.Search?.Trim() is { Length: > 0 } search)
        {
            rows = rows.Where(t => Contains(t.FullName, search) || Contains(t.FullNameEn, search) || Contains(t.EmployeeCode, search) || Contains(t.Email, search));
        }

        List<UserSummary> filtered = [.. rows];
        (int page, int size) = PageResponse<TeacherItem>.Normalize(query.Page, query.PageSize);
        if (!PageWindow.TrySkip(page, size, out int skip))
        {
            return PageResponse<TeacherItem>.Empty(page, size, filtered.Count);
        }

        List<UserSummary> pageRows = [.. filtered.Skip(skip).Take(size)];
        IReadOnlyDictionary<Guid, int> running = await counts.RunningByTeacherAsync(query.BranchId, [.. pageRows.Select(r => r.Id)], ct);
        return new PageResponse<TeacherItem>(
            [.. pageRows.Select(t => new TeacherItem(t.Id, t.FullName, t.FullNameEn, t.Email, t.EmployeeCode, links.PrimarySubject(t.Id),
                links.SubjectsOf(t.Id), links.GradesOf(t.Id), running.GetValueOrDefault(t.Id)))],
            page, size, filtered.Count);
    }

    private static bool Contains(string? value, string search) => value?.Contains(search, StringComparison.OrdinalIgnoreCase) == true;
}

internal sealed class TeacherLookupHandler(EducationDbContext db, TeacherReads reads) : IQueryHandler<TeacherLookupQuery, IReadOnlyList<TeacherOption>>
{
    public async Task<Result<IReadOnlyList<TeacherOption>>> HandleAsync(TeacherLookupQuery query, CancellationToken ct = default)
    {
        (Guid? gradeId, Guid? subjectId) = (query.GradeId, query.SubjectId);
        if (query.GradeSubjectId is { } gs
            && await db.GradeSubjects.AsNoTracking().Where(g => g.Id == gs).Select(g => new { g.GradeId, g.SubjectId }).FirstOrDefaultAsync(ct) is { } pair)
        {
            (gradeId, subjectId) = (pair.GradeId, pair.SubjectId);
        }

        List<UserSummary> teachers = await reads.TeachersOfBranchAsync(query.BranchId, ct);
        TeacherReads.Links links = await reads.LinksAsync([.. teachers.Select(t => t.Id)], ct);
        string? search = query.Search?.Trim();
        return Result.Success<IReadOnlyList<TeacherOption>>(
        [
            .. teachers
                .Where(t => string.IsNullOrEmpty(search)
                    || t.FullName.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || t.FullNameEn?.Contains(search, StringComparison.OrdinalIgnoreCase) == true
                    || t.EmployeeCode?.Contains(search, StringComparison.OrdinalIgnoreCase) == true)
                .Select(t => new TeacherOption(t.Id, t.FullName, t.FullNameEn, t.EmployeeCode,
                    (subjectId is null || links.Subjects.Any(s => s.UserId == t.Id && s.SubjectId == subjectId))
                    && (gradeId is null || links.Grades.Any(g => g.UserId == t.Id && g.GradeId == gradeId))))
                .OrderByDescending(o => o.IsSpecialized).ThenBy(o => o.FullName, StringComparer.Ordinal)
                .Take(200),
        ]);
    }
}

internal sealed class GetTeacherHandler(TeacherReads reads, IUserDirectory users) : IQueryHandler<GetTeacherQuery, TeacherDetails>
{
    public async Task<Result<TeacherDetails>> HandleAsync(GetTeacherQuery query, CancellationToken ct = default) =>
        await reads.IsTeacherAsync(query.BranchId, query.UserId, ct) && await users.GetAsync(query.UserId, ct) is { } user
            ? await reads.DetailsAsync(user, ct)
            : EducationErrors.TeacherNotFound;
}

/// <summary>
/// One save for a new teacher (teachers plan T2): the account through Identity's own commands, so its validation,
/// delegation limits and audit apply, then the specialization here. If the specialization save fails after the
/// account was made, repeating the request finds the user by email and completes it.
/// </summary>
internal sealed class CreateTeacherHandler(
    EducationDbContext db,
    TeacherReads reads,
    IUserDirectory users,
    IDefinitionDirectory definitions,
    ICommandHandler<CreateUserCommand, CreatedUser> createUser,
    ICommandHandler<AssignRoleCommand, AssignmentItem> assignRole,
    ICurrentUser currentUser,
    TimeProvider clock) : ICommandHandler<CreateTeacherCommand, TeacherDetails>
{
    public async Task<Result<TeacherDetails>> HandleAsync(CreateTeacherCommand command, CancellationToken ct = default)
    {
        Result<SpecializationRules.Clean> clean = await SpecializationRules.CheckAsync(definitions, command.Specialization, requireBoth: true, [], ct);
        if (clean.IsFailure)
        {
            return clean.Error;
        }

        Guid? roleId = command.RoleId ?? await users.GetSystemRoleIdAsync("teacher", ct);
        if (roleId is not { } role || !await users.RoleCarriesAsync(role, EducationPermissions.TeachingAssignable, ct))
        {
            return EducationErrors.RoleNotTeaching;
        }

        Guid[] branches = [command.BranchId, .. (command.OtherBranchIds ?? []).Where(b => b != command.BranchId).Distinct()];
        TeacherPersonInput person = command.Person;
        string? temporaryPassword = null;
        Guid userId;
        if (await users.FindByEmailAsync(person.Email ?? string.Empty, ct) is { } existing)
        {
            if (await reads.IsTeacherAsync(command.BranchId, existing.Id, ct)
                && await db.TeacherSubjects.AnyAsync(t => t.UserId == existing.Id, ct))
            {
                return EducationErrors.AlreadyTeacher;
            }

            IReadOnlySet<Guid> already = await users.GetBranchesHoldingAsync(existing.Id, EducationPermissions.TeachingAssignable, ct);
            foreach (Guid branch in branches.Where(b => !already.Contains(b)))
            {
                Result<AssignmentItem> assigned = await assignRole.HandleAsync(new AssignRoleCommand(existing.Id, role, branch), ct);
                if (assigned.IsFailure && assigned.Error.Code != "identity.access.already_assigned")
                {
                    return assigned.Error;
                }
            }

            userId = existing.Id;
        }
        else
        {
            Result<CreatedUser> created = await createUser.HandleAsync(new CreateUserCommand(
                person.FullName ?? string.Empty, person.Email ?? string.Empty, person.PhoneNumber, person.PreferredLanguage,
                [.. branches.Select(b => new InitialAssignment(role, b))], command.SendInvitation,
                new UserProfileFields(person.FullNameEn, person.Gender, person.EmployeeCode, person.NationalId, person.JobTitle,
                    person.Qualification, person.HireDate)), ct);
            if (created.IsFailure)
            {
                return created.Error;
            }

            userId = created.Value!.User.Id;
            temporaryPassword = created.Value.TemporaryPassword;
        }

        await SpecializationRules.ApplyAsync(db, userId, clean.Value!, currentUser.UserId, clock.GetUtcNow(), ct);
        db.Outbox().Enqueue(new TeacherSpecializationsChanged(Guid.CreateVersion7(), clock.GetUtcNow(), userId));
        await db.SaveChangesAsync(ct);
        UserSummary user = (await users.GetAsync(userId, ct))!;
        return await reads.DetailsAsync(user, ct, temporaryPassword);
    }
}

internal sealed class SetTeacherSpecializationHandler(
    EducationDbContext db,
    TeacherReads reads,
    IUserDirectory users,
    IDefinitionDirectory definitions,
    TeachingCounts counts,
    ICurrentUser currentUser,
    TimeProvider clock) : ICommandHandler<SetTeacherSpecializationCommand, TeacherDetails>
{
    public async Task<Result<TeacherDetails>> HandleAsync(SetTeacherSpecializationCommand command, CancellationToken ct = default)
    {
        if (!await reads.IsTeacherAsync(command.BranchId, command.UserId, ct) || await users.GetAsync(command.UserId, ct) is not { } user)
        {
            return EducationErrors.TeacherNotFound;
        }

        Guid[] currentDiagnoses = [.. await db.TeacherDiagnoses.AsNoTracking().Where(t => t.UserId == command.UserId).Select(t => t.DiagnosisId).ToListAsync(ct)];
        Result<SpecializationRules.Clean> clean = await SpecializationRules.CheckAsync(definitions, command.Input, requireBoth: false, currentDiagnoses, ct);
        if (clean.IsFailure)
        {
            return clean.Error;
        }

        if (await counts.UsesRemovedAsync(command.UserId, clean.Value!.Subjects, clean.Value.Grades, ct))
        {
            return EducationErrors.SpecializationInUse;
        }

        await SpecializationRules.ApplyAsync(db, command.UserId, clean.Value, currentUser.UserId, clock.GetUtcNow(), ct);
        db.Outbox().Enqueue(new TeacherSpecializationsChanged(Guid.CreateVersion7(), clock.GetUtcNow(), command.UserId));
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(user, ct);
    }
}

/// <summary>Assignment counts the teacher screens need. "Running" means not ended, or ending in a term that has
/// not started yet.</summary>
internal sealed class TeachingCounts(EducationDbContext db, TimeProvider clock)
{
    public IQueryable<TeachingAssignment> Running()
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        return db.TeachingAssignments.AsNoTracking()
            .Where(a => a.EndTermId == null || db.AcademicTerms.Any(t => t.Id == a.EndTermId && t.StartDate > today));
    }

    public async Task<IReadOnlyDictionary<Guid, int>> RunningByTeacherAsync(Guid branchId, IReadOnlyCollection<Guid> userIds, CancellationToken ct) =>
        await Running().Where(a => a.BranchId == branchId && userIds.Contains(a.UserId))
            .GroupBy(a => a.UserId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

    /// <summary>Whether a running subject assignment of the teacher uses a subject or grade outside the new sets.</summary>
    public Task<bool> UsesRemovedAsync(Guid userId, IReadOnlyCollection<Guid> subjects, IReadOnlyCollection<Guid> grades, CancellationToken ct) =>
        Running().AnyAsync(a => a.UserId == userId && a.Kind == AssignmentKind.Subject
            && (!subjects.Contains(a.SubjectId!.Value) || !grades.Contains(a.GradeId!.Value)), ct);
}
