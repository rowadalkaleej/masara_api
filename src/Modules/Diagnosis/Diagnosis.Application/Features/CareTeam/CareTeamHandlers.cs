using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Diagnosis.Contracts;
using Diagnosis.Contracts.CareTeam;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain;
using Diagnosis.Domain.CareTeam;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;
using Students.Contracts;

namespace Diagnosis.Application.Features.CareTeam;

internal sealed class GetCareTeamHandler(DiagnosisAccess access, CareTeamReads reads) : IQueryHandler<GetCareTeamQuery, CareTeamPage>
{
    public async Task<Result<CareTeamPage>> HandleAsync(GetCareTeamQuery query, CancellationToken ct = default)
    {
        StudentAccess may = await access.ToStudentAsync(query.StudentId, ct);
        return may == StudentAccess.None ? DiagnosisErrors.StudentNotFound : await reads.PageAsync(query.StudentId, may, ct);
    }
}

/// <summary>Who can be added, for those who may add someone.</summary>
internal sealed class ListCareTeamCandidatesHandler(
    DiagnosisDbContext db, DiagnosisAccess access, IStudentDirectory students, IUserDirectory users, CareTeamReads reads)
    : IQueryHandler<ListCareTeamCandidatesQuery, IReadOnlyList<CareTeamCandidate>>
{
    public async Task<Result<IReadOnlyList<CareTeamCandidate>>> HandleAsync(ListCareTeamCandidatesQuery query, CancellationToken ct = default)
    {
        StudentAccess may = await access.ToStudentAsync(query.StudentId, ct);
        if (may == StudentAccess.None || (await students.GetAsync([query.StudentId], ct)).SingleOrDefault() is not { } student)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        if (await access.CareTeamAddingAsync(student.BranchId, may, ct) == CareTeamAdding.Nobody)
        {
            return DiagnosisErrors.CareTeamNotAllowed;
        }

        List<Guid> members = await db.CareTeamMembers.AsNoTracking()
            .Where(m => m.StudentId == student.Id && m.RemovedAt == null).Select(m => m.UserId).ToListAsync(ct);
        IEnumerable<Guid> staff = (await users.GetTeachersAndSpecialistsAsync([student.BranchId], ct: ct)).Select(s => s.UserId).Except(members);
        string search = query.Search?.Trim() ?? string.Empty;
        UserSummary[] found = [.. (await users.GetManyAsync(staff, ct))
            .Where(u => search.Length == 0 || Has(u.FullName, search) || Has(u.FullNameEn, search) || Has(u.EmployeeCode, search))];

        IReadOnlyList<CatalogName> required = (await reads.RequiredAsync([student.Id], ct)).GetValueOrDefault(student.Id, []);
        IReadOnlyDictionary<Guid, IReadOnlyList<CatalogName>> held = await reads.SpecializationsAsync([.. found.Select(u => u.Id)], ct);
        return Result.Success<IReadOnlyList<CareTeamCandidate>>(
        [
            .. found.Select(u => new CareTeamCandidate(new DiagnosisActor(u.Id, u.FullName, u.FullNameEn), held[u.Id], CareTeamReads.Matches(required, held[u.Id])))
                .OrderByDescending(c => c.Matches).ThenBy(c => c.User.FullName, StringComparer.Ordinal).ThenBy(c => c.User.Id)
                .Take(ListCareTeamCandidatesQuery.Max),
        ]);
    }

    private static bool Has(string? value, string search) => value?.Contains(search, StringComparison.OrdinalIgnoreCase) == true;
}

internal sealed class AddCareTeamMemberValidator : AbstractValidator<AddCareTeamMemberCommand>
{
    public AddCareTeamMemberValidator() => RuleFor(c => c.UserId).NotNull();
}

/// <summary>Being on the care team is what gives access, so the student is in the member's account at once.</summary>
internal sealed class AddCareTeamMemberHandler(
    DiagnosisDbContext db, DiagnosisAccess access, IStudentDirectory students, IUserDirectory users, CareTeamReads reads, TimeProvider clock)
    : ICommandHandler<AddCareTeamMemberCommand, CareTeamPage>
{
    public async Task<Result<CareTeamPage>> HandleAsync(AddCareTeamMemberCommand command, CancellationToken ct = default)
    {
        StudentAccess may = await access.ToStudentAsync(command.StudentId, ct);
        if (may == StudentAccess.None || (await students.GetAsync([command.StudentId], ct)).SingleOrDefault() is not { } student)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        CareTeamAdding adding = await access.CareTeamAddingAsync(student.BranchId, may, ct);
        if (adding == CareTeamAdding.Nobody)
        {
            return DiagnosisErrors.CareTeamNotAllowed;
        }

        Guid userId = command.UserId!.Value;
        if ((await users.GetTeachersAndSpecialistsAsync([student.BranchId], [userId], ct)).Count == 0)
        {
            return DiagnosisErrors.CareTeamNotStaffOfBranch;
        }

        if (adding == CareTeamAdding.Matching && !CareTeamReads.Matches(
            (await reads.RequiredAsync([student.Id], ct)).GetValueOrDefault(student.Id, []), (await reads.SpecializationsAsync([userId], ct))[userId]))
        {
            return DiagnosisErrors.CareTeamOutsideSpecialization;
        }

        if (await db.CareTeamMembers.AnyAsync(m => m.StudentId == student.Id && m.UserId == userId && m.RemovedAt == null, ct))
        {
            return DiagnosisErrors.CareTeamAlreadyMember;
        }

        db.CareTeamMembers.Add(CareTeamMember.Add(student.Id, userId, access.UserId, clock.GetUtcNow()));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Someone else added them at the same moment.
            return DiagnosisErrors.CareTeamAlreadyMember;
        }

        return await reads.PageAsync(student.Id, may, ct);
    }
}

/// <summary>Ends the membership. The row stays, with who removed them and when.</summary>
internal sealed class RemoveCareTeamMemberHandler(DiagnosisDbContext db, DiagnosisAccess access, CareTeamReads reads, TimeProvider clock)
    : ICommandHandler<RemoveCareTeamMemberCommand, CareTeamPage>
{
    public async Task<Result<CareTeamPage>> HandleAsync(RemoveCareTeamMemberCommand command, CancellationToken ct = default)
    {
        StudentAccess may = await access.ToStudentAsync(command.StudentId, ct);
        if (may == StudentAccess.None)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        if (may != StudentAccess.Change)
        {
            return DiagnosisErrors.CareTeamNotAllowed;
        }

        if (await db.CareTeamMembers.SingleOrDefaultAsync(m => m.StudentId == command.StudentId && m.UserId == command.UserId && m.RemovedAt == null, ct)
            is not { } member)
        {
            return DiagnosisErrors.CareTeamNotMember;
        }

        member.Remove(access.UserId, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return await reads.PageAsync(command.StudentId, may, ct);
    }
}

internal sealed class ListMyCareTeamStudentsHandler(DiagnosisDbContext db, DiagnosisAccess access, PeopleReads people)
    : IQueryHandler<ListMyCareTeamStudentsQuery, PageResponse<CareTeamStudent>>
{
    public async Task<Result<PageResponse<CareTeamStudent>>> HandleAsync(ListMyCareTeamStudentsQuery query, CancellationToken ct = default)
    {
        (int page, int size) = PageResponse<CareTeamStudent>.Normalize(query.Page, query.PageSize);
        Guid me = access.UserId;
        List<CareTeamMember> rows = await db.CareTeamMembers.AsNoTracking().Where(m => m.UserId == me && m.RemovedAt == null)
            .OrderByDescending(m => m.AddedAt).ThenByDescending(m => m.Id).ToListAsync(ct);

        // Only the students the caller has access to now: one who moved to another branch is not theirs.
        IReadOnlyDictionary<Guid, TeacherOrSpecialist> mine = await access.CareTeamsOfCallerAsync([.. rows.Select(m => m.StudentId)], ct);
        rows.RemoveAll(m => !mine.ContainsKey(m.StudentId));
        if (!PageWindow.TrySkip(page, size, out int skip))
        {
            return PageResponse<CareTeamStudent>.Empty(page, size, rows.Count);
        }

        CareTeamMember[] shown = [.. rows.Skip(skip).Take(size)];
        IReadOnlyDictionary<Guid, DiagnosisStudent> students = await people.StudentsAsync(shown.Select(m => m.StudentId), ct);
        return new PageResponse<CareTeamStudent>([.. shown.Select(m => new CareTeamStudent(students[m.StudentId], m.AddedAt))], page, size, rows.Count);
    }
}

internal sealed class ListUncoveredCareTeamsHandler(
    DiagnosisDbContext db, DiagnosisAccess access, IStudentDirectory directory, PeopleReads people, CareTeamReads reads)
    : IQueryHandler<ListUncoveredCareTeamsQuery, IReadOnlyList<UncoveredCareTeam>>
{
    public async Task<Result<IReadOnlyList<UncoveredCareTeam>>> HandleAsync(ListUncoveredCareTeamsQuery query, CancellationToken ct = default)
    {
        IReadOnlySet<Guid> branches = await access.ManagedBranchesAsync(ct);
        if (branches.Count == 0)
        {
            return Result.Success<IReadOnlyList<UncoveredCareTeam>>([]);
        }

        // Without a Current medical diagnosis nothing is required.
        List<Guid> diagnosed = await db.MedicalDiagnoses.AsNoTracking().Where(d => d.State == MedicalDiagnosisState.Current)
            .Select(d => d.StudentId).Distinct().ToListAsync(ct);
        IEnumerable<Guid> asked = (await directory.GetAsync(diagnosed, ct))
            .Where(s => branches.Contains(s.BranchId) && s.IsApplicantOrEnrolled).Select(s => s.Id);
        DiagnosisStudent[] students =
            [.. (await people.StudentsAsync(asked, ct)).Values.OrderBy(s => s.FullNameAr, StringComparer.Ordinal).ThenBy(s => s.Id)];
        IReadOnlyDictionary<Guid, CareTeamNow> teams = await reads.NowAsync(students, ct);
        return Result.Success<IReadOnlyList<UncoveredCareTeam>>(
        [
            .. students.Select(s => new UncoveredCareTeam(s, teams[s.Id].Required.Count(r => !teams[s.Id].Covered.Contains(r.Id))))
                .Where(u => u.MissingCount > 0),
        ]);
    }
}
