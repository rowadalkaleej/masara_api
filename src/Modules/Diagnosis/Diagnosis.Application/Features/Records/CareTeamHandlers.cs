using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Diagnosis.Application.Features.Lookups;
using Diagnosis.Contracts.Records;
using Diagnosis.Domain;
using Diagnosis.Domain.Records;
using Diagnosis.Infrastructure.Persistence;
using Education.Contracts;
using Education.Contracts.Teaching;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Diagnosis.Application.Features.Records;

/// <summary>The care team of a student per academic year (plan A4, R10).</summary>
internal sealed class CareTeamReads(DiagnosisDbContext db, IUserDirectory users, LookupReads lookups)
{
    public async Task<IReadOnlyList<CareTeamMemberItem>> ListAsync(Guid studentId, Guid yearId, CancellationToken ct)
    {
        List<CareTeamMember> members = await db.CareTeam.AsNoTracking().Where(m => m.StudentId == studentId && m.AcademicYearId == yearId)
            .OrderBy(m => m.CreatedAt).ToListAsync(ct);
        return await MapAsync(members, ct);
    }

    public async Task<IReadOnlyList<CareTeamMemberItem>> MapAsync(IReadOnlyList<CareTeamMember> members, CancellationToken ct)
    {
        var people = (await users.GetManyAsync(members.Select(m => m.UserId).Distinct(), ct)).ToDictionary(u => u.Id);
        Dictionary<Guid, Discipline> disciplines = await lookups.DisciplinesAsync(ct);
        return [.. members.OrderBy(m => disciplines[m.DisciplineId].Sequence).ThenBy(m => m.CreatedAt).Select(m =>
        {
            Discipline d = disciplines[m.DisciplineId];
            return new CareTeamMemberItem(
                m.Id, m.StudentId, m.AcademicYearId, m.UserId, people.GetValueOrDefault(m.UserId)?.FullName, people.GetValueOrDefault(m.UserId)?.Email,
                d.Id, d.Code, d.NameAr, d.NameEn, m.SubjectId, m.Role, m.CreatedAt);
        })];
    }
}

internal sealed class ListCareTeamHandler(DiagnosisAccess access, CareTeamReads reads, IStudentDirectory students)
    : IQueryHandler<ListCareTeamQuery, IReadOnlyList<CareTeamMemberItem>>
{
    public async Task<Result<IReadOnlyList<CareTeamMemberItem>>> HandleAsync(ListCareTeamQuery query, CancellationToken ct = default)
    {
        if (await access.StudentAsync(query.StudentId, ct) is null)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        Guid? year = query.AcademicYearId ?? (await students.GetCurrentEnrolmentAsync(query.StudentId, ct))?.AcademicYearId;
        return year is { } y ? Result.Success(await reads.ListAsync(query.StudentId, y, ct)) : Result.Success<IReadOnlyList<CareTeamMemberItem>>([]);
    }
}

internal sealed class AddCareTeamMemberHandler(DiagnosisDbContext db, DiagnosisAccess access, CareTeamReads reads, IStudentDirectory students,
    IUserDirectory users, IEducationDirectory education, TimeProvider clock) : ICommandHandler<AddCareTeamMemberCommand, CareTeamMemberItem>
{
    public async Task<Result<CareTeamMemberItem>> HandleAsync(AddCareTeamMemberCommand command, CancellationToken ct = default)
    {
        if (await access.StudentAsync(command.StudentId, ct) is not { Rights.CanManageCareTeam: true } student)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        CareTeamMemberInput input = command.Input;
        if (await db.Disciplines.AsNoTracking().SingleOrDefaultAsync(d => d.Id == input.DisciplineId, ct) is not { IsActive: true } discipline
            || (input.Role?.Length ?? 0) > CareTeamMember.RoleMaxLength)
        {
            return DiagnosisErrors.MemberInvalid;
        }

        Guid? year = input.AcademicYearId ?? (await students.GetCurrentEnrolmentAsync(command.StudentId, ct))?.AcademicYearId;
        if (year is not { } yearId)
        {
            return DiagnosisErrors.NoEnrolment;
        }

        // Review finding 9: the year and subject sent must exist.
        if (input.AcademicYearId is { } given && !await education.YearExistsAsync(given, ct))
        {
            return DiagnosisErrors.YearInvalid;
        }

        if (discipline.NeedsSubject && input.SubjectId is { } subjectId && !await education.SubjectExistsAsync(subjectId, ct))
        {
            return DiagnosisErrors.SubjectInvalid;
        }

        if (!await IsStaffAsync(users, student.BranchId, input.UserId, ct))
        {
            return DiagnosisErrors.MemberInvalid;
        }

        Guid? subject = discipline.NeedsSubject ? input.SubjectId : null;
        if (await db.CareTeam.AnyAsync(m => m.StudentId == command.StudentId && m.AcademicYearId == yearId && m.UserId == input.UserId
            && m.DisciplineId == discipline.Id && m.SubjectId == subject, ct))
        {
            return DiagnosisErrors.MemberDuplicate;
        }

        var member = CareTeamMember.Create(command.StudentId, yearId, input.UserId, discipline, subject, input.Role, clock.GetUtcNow());
        db.CareTeam.Add(member);
        await db.SaveChangesAsync(ct);
        return (await reads.MapAsync([member], ct))[0];
    }

    /// <summary>Staff = an active user holding a role in the branch (parents hold a platform role only).</summary>
    internal static async Task<bool> IsStaffAsync(IUserDirectory users, Guid branchId, Guid userId, CancellationToken ct)
    {
        if (await users.GetAsync(userId, ct) is not { IsActive: true } user)
        {
            return false;
        }

        PageResponse<BranchUser> found = await users.SearchUsersInBranchAsync(branchId, user.Email, 1, 20, ct);
        return found.Items.Any(u => u.Id == userId);
    }
}

internal sealed class RemoveCareTeamMemberHandler(DiagnosisDbContext db, DiagnosisAccess access) : ICommandHandler<RemoveCareTeamMemberCommand>
{
    public async Task<Result> HandleAsync(RemoveCareTeamMemberCommand command, CancellationToken ct = default)
    {
        if (await access.StudentAsync(command.StudentId, ct) is not { Rights.CanManageCareTeam: true })
        {
            return DiagnosisErrors.StudentNotFound;
        }

        if (await db.CareTeam.SingleOrDefaultAsync(m => m.Id == command.MemberId && m.StudentId == command.StudentId, ct) is not { } member)
        {
            return DiagnosisErrors.MemberNotFound;
        }

        db.CareTeam.Remove(member);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Adds the teachers of the student's group this term, one per subject, as subject teachers (R10).</summary>
internal sealed class FillCareTeamFromTeachingHandler(
    DiagnosisDbContext db, DiagnosisAccess access, CareTeamReads reads, IStudentDirectory students, IEducationDirectory education,
    ITeacherDirectory teachers, TimeProvider clock) : ICommandHandler<FillCareTeamFromTeachingCommand, IReadOnlyList<CareTeamMemberItem>>
{
    public async Task<Result<IReadOnlyList<CareTeamMemberItem>>> HandleAsync(FillCareTeamFromTeachingCommand command, CancellationToken ct = default)
    {
        if (await access.StudentAsync(command.StudentId, ct) is not { Rights.CanManageCareTeam: true } student)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        if (await students.GetCurrentEnrolmentAsync(command.StudentId, ct) is not { } enrolment)
        {
            return DiagnosisErrors.NoEnrolment;
        }

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        IReadOnlyList<TermSummary> terms = await education.GetTermsAsync(enrolment.AcademicYearId, ct);
        TermSummary? term = terms.OrderBy(t => t.StartDate).FirstOrDefault(t => t.EndDate >= today) ?? terms.OrderBy(t => t.StartDate).LastOrDefault();
        if (term is null)
        {
            return Result.Success(await reads.ListAsync(command.StudentId, enrolment.AcademicYearId, ct));
        }

        Guid? program = (await education.GetGroupsAsync([enrolment.GroupId], ct)).SingleOrDefault()?.ProgramId;
        DateOnly on = today < term.StartDate ? term.StartDate : today > term.EndDate ? term.EndDate : today;
        IReadOnlyList<GradeSubjectSummary> subjects = await education.GetGradeSubjectsAsync(enrolment.GradeId, program, on, ct);
        List<CareTeamMember> existing = await db.CareTeam.Where(m => m.StudentId == command.StudentId && m.AcademicYearId == enrolment.AcademicYearId).ToListAsync(ct);
        DateTimeOffset now = clock.GetUtcNow();
        // The subject teachers' discipline: the first active one split per subject.
        if (await db.Disciplines.AsNoTracking().Where(d => d.IsActive && d.NeedsSubject).OrderBy(d => d.Sequence).FirstOrDefaultAsync(ct) is not { } discipline)
        {
            return DiagnosisErrors.DisciplineMissing;
        }

        foreach (GradeSubjectSummary subject in subjects)
        {
            foreach (TeachingAssignmentRef teacher in await teachers.GetTeachersOfAsync(student.BranchId, subject.GradeSubjectId, enrolment.GroupId, term.Id, ct))
            {
                if (existing.Any(m => m.UserId == teacher.UserId && m.DisciplineId == discipline.Id && m.SubjectId == subject.SubjectId))
                {
                    continue;
                }

                var member = CareTeamMember.Create(command.StudentId, enrolment.AcademicYearId, teacher.UserId, discipline, subject.SubjectId, null, now);
                existing.Add(member);
                db.CareTeam.Add(member);
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(await reads.ListAsync(command.StudentId, enrolment.AcademicYearId, ct));
    }
}

internal sealed class SearchCareTeamCandidatesHandler(DiagnosisAccess access, IUserDirectory users)
    : IQueryHandler<SearchCareTeamCandidatesQuery, IReadOnlyList<CareTeamCandidate>>
{
    public async Task<Result<IReadOnlyList<CareTeamCandidate>>> HandleAsync(SearchCareTeamCandidatesQuery query, CancellationToken ct = default)
    {
        if (await access.StudentAsync(query.StudentId, ct) is not { Rights.CanManageCareTeam: true } student)
        {
            return DiagnosisErrors.StudentNotFound;
        }

        PageResponse<BranchUser> found = await users.SearchUsersInBranchAsync(student.BranchId, query.Search, 1, 30, ct);
        return found.Items.Where(u => u.IsActive).Select(u => new CareTeamCandidate(u.Id, u.FullName, u.Email)).ToList();
    }
}

internal sealed class GetStudentDiagnosisRightsHandler(DiagnosisAccess access) : IQueryHandler<GetStudentDiagnosisRightsQuery, StudentDiagnosisRights>
{
    public async Task<Result<StudentDiagnosisRights>> HandleAsync(GetStudentDiagnosisRightsQuery query, CancellationToken ct = default) =>
        await access.StudentAsync(query.StudentId, ct) is { } student ? student.Rights : DiagnosisErrors.StudentNotFound;
}
