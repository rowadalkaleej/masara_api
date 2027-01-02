using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Pagination;
using Diagnosis.Contracts;
using Diagnosis.Contracts.CareTeam;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain;
using Diagnosis.Domain.CareTeam;
using Diagnosis.Domain.Sections;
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
internal sealed class ListCareTeamCandidatesHandler(DiagnosisAccess access, IStudentDirectory students, CareTeamReads reads)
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

        return Result.Success(await reads.StaffAsync(student, query.Search, query.Sort, await reads.MemberIdsAsync(student.Id, ct), ct));
    }
}

internal sealed class AddCareTeamMemberValidator : AbstractValidator<AddCareTeamMemberCommand>
{
    public AddCareTeamMemberValidator() => RuleFor(c => c.UserId).NotNull();
}

/// <summary>Being on the care team is what gives access, so the student is in the member's account at once.</summary>
internal sealed class AddCareTeamMemberHandler(
    DiagnosisDbContext db, DiagnosisAccess access, IStudentDirectory students, IUserDirectory users, CareTeamReads reads, CareTeamWrites writes,
    TimeProvider clock) : ICommandHandler<AddCareTeamMemberCommand, CareTeamPage>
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

        if (!await writes.JoinAsync(student.Id, userId, ct))
        {
            return DiagnosisErrors.CareTeamAlreadyMember;
        }

        // Sections they had before do not wait for a new assignee any more.
        db.Outbox().Enqueue(new SupervisorWorkChanged(Guid.CreateVersion7(), clock.GetUtcNow(), student.Id));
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

/// <summary>Ends the membership. The row stays, with who removed them and when. The sections they were to fill keep their name
/// and wait for somebody else; the Supervisors are told when there are any. The conversations they were added to end for
/// them too.</summary>
internal sealed class RemoveCareTeamMemberHandler(
    DiagnosisDbContext db, DiagnosisAccess access, CareTeamReads reads, CareTeamWrites writes, TimeProvider clock)
    : ICommandHandler<RemoveCareTeamMemberCommand, CareTeamPage>
{
    public async Task<Result<CareTeamPage>> HandleAsync(RemoveCareTeamMemberCommand command, CancellationToken ct = default)
    {
        if (await access.RefusalAsync(command.StudentId, DiagnosisErrors.StudentNotFound, DiagnosisErrors.CareTeamNotAllowed, ct) is { } refusal)
        {
            return refusal;
        }

        // Before the member, as when a section is given to someone. So nobody changes a section with a right that ends here, and
        // who has which section is still true when this is saved.
        if (await db.OpenEducationalDiagnoses.Where(d => d.StudentId == command.StudentId).Select(d => (Guid?)d.Id).SingleOrDefaultAsync(ct) is { } open)
        {
            await db.LockDiagnosisAsync(open, ct);
        }

        await writes.LockAsync(command.StudentId, command.UserId, ct);
        if (await db.CareTeamMembers.SingleOrDefaultAsync(m => m.StudentId == command.StudentId && m.UserId == command.UserId && m.RemovedAt == null, ct)
            is not { } member)
        {
            return DiagnosisErrors.CareTeamNotMember;
        }

        DateTimeOffset now = clock.GetUtcNow();
        member.Remove(access.UserId, now);
        db.Outbox().Enqueue(new CareTeamMemberLeft(Guid.CreateVersion7(), now, command.StudentId, command.UserId, access.UserId));
        if (await db.OpenEducationalDiagnoses.Where(d => d.StudentId == command.StudentId)
            .AnyAsync(d => db.Sections.Any(s => s.EducationalDiagnosisId == d.Id && s.AssigneeId == command.UserId && s.State != SectionState.Signed), ct))
        {
            db.Outbox().Enqueue(new SectionsLeftToReassign(Guid.CreateVersion7(), now, command.StudentId, access.UserId));
        }

        await db.SaveChangesAsync(ct);
        return await reads.PageAsync(command.StudentId, StudentAccess.Change, ct);
    }
}

internal sealed class ListMyCareTeamStudentsHandler(DiagnosisDbContext db, DiagnosisAccess access, IStudentDirectory directory)
    : IQueryHandler<ListMyCareTeamStudentsQuery, PageResponse<CareTeamStudent>>
{
    public async Task<Result<PageResponse<CareTeamStudent>>> HandleAsync(ListMyCareTeamStudentsQuery query, CancellationToken ct = default)
    {
        (int page, int size) = PageResponse<CareTeamStudent>.Normalize(query.Page, query.PageSize);
        Guid me = access.UserId;
        List<CareTeamMember> rows = await db.CareTeamMembers.AsNoTracking().Where(m => m.UserId == me && m.RemovedAt == null)
            .OrderByDescending(m => m.AddedAt).ThenByDescending(m => m.Id).ToListAsync(ct);

        // Only the students the caller has access to now: one who moved to another branch is not theirs.
        var students = (await directory.GetAsync(rows.Select(m => m.StudentId), ct)).ToDictionary(s => s.Id);
        IReadOnlyDictionary<Guid, TeacherOrSpecialist> mine = await access.CareTeamsOfCallerAsync(students.Values, ct);
        rows.RemoveAll(m => !mine.ContainsKey(m.StudentId));
        if (!PageWindow.TrySkip(page, size, out int skip))
        {
            return PageResponse<CareTeamStudent>.Empty(page, size, rows.Count);
        }

        return new PageResponse<CareTeamStudent>(
            [.. rows.Skip(skip).Take(size).Select(m => new CareTeamStudent(PeopleReads.NameOf(students[m.StudentId]), m.AddedAt))], page, size, rows.Count);
    }
}

internal sealed class ListUncoveredCareTeamsHandler(
    CatalogBasisReads basis, DiagnosisAccess access, IStudentDirectory directory, CareTeamReads reads)
    : IQueryHandler<ListUncoveredCareTeamsQuery, IReadOnlyList<UncoveredCareTeam>>
{
    public async Task<Result<IReadOnlyList<UncoveredCareTeam>>> HandleAsync(ListUncoveredCareTeamsQuery query, CancellationToken ct = default)
    {
        IReadOnlySet<Guid> branches = await access.ManagedBranchesAsync(ct);
        if (branches.Count == 0)
        {
            return Result.Success<IReadOnlyList<UncoveredCareTeam>>([]);
        }

        HashSet<Guid> ofBranches = [];
        foreach (Guid branch in branches)
        {
            ofBranches.UnionWith(await directory.GetIdsInBranchAsync(branch, ct));
        }

        // For everyone else nothing is required.
        DiagnosisStudent[] students =
        [
            .. (await directory.GetAsync(await basis.StudentsAsync(ofBranches, ct), ct)).Where(s => s.IsApplicantOrEnrolled)
                .Select(PeopleReads.NameOf).OrderBy(s => s.FullNameAr, StringComparer.Ordinal).ThenBy(s => s.Id),
        ];
        IReadOnlyDictionary<Guid, CareTeamNow> teams = await reads.NowAsync(students, ct);
        return Result.Success<IReadOnlyList<UncoveredCareTeam>>(
        [
            .. students.Select(s => new UncoveredCareTeam(s, teams[s.Id].Required.Count(r => !teams[s.Id].Covered.Contains(r.Id))))
                .Where(u => u.MissingCount > 0),
        ]);
    }
}
