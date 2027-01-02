using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Diagnosis.Application.Features.CareTeam;
using Diagnosis.Application.Features.EducationalDiagnoses;
using Diagnosis.Contracts;
using Diagnosis.Contracts.CareTeam;
using Diagnosis.Contracts.EducationalDiagnoses;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Contracts.Sections;
using Diagnosis.Domain;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Diagnosis.Application.Features.Sections;

internal sealed class ListSectionOptionsHandler(DiagnosisDbContext db, EducationalDiagnosisReads diagnoses, OfferReads offer)
    : IQueryHandler<ListSectionOptionsQuery, IReadOnlyList<SectionOption>>
{
    public async Task<Result<IReadOnlyList<SectionOption>>> HandleAsync(ListSectionOptionsQuery query, CancellationToken ct = default)
    {
        Result<EducationalDiagnosis> found = await diagnoses.FindAsSupervisorAsync(query.EducationalDiagnosisId, DiagnosisErrors.SectionSupervisorOnly, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        List<Guid> picked = await db.Sections.Where(s => s.EducationalDiagnosisId == query.EducationalDiagnosisId).Select(s => s.DisciplineId).ToListAsync(ct);
        return Result.Success<IReadOnlyList<SectionOption>>(
        [
            .. (await offer.DisciplinesAsync(found.Value!.StudentId, ct)).Where(d => !picked.Contains(d.Id))
                .Select(d => new SectionOption(new CatalogName(d.Id, d.Code, d.NameAr, d.NameEn), d.IsLinked)),
        ]);
    }
}

internal sealed class ListSectionAssigneesHandler(EducationalDiagnosisReads diagnoses, IStudentDirectory students, CareTeamReads careTeam)
    : IQueryHandler<ListSectionAssigneesQuery, IReadOnlyList<SectionAssignee>>
{
    public async Task<Result<IReadOnlyList<SectionAssignee>>> HandleAsync(ListSectionAssigneesQuery query, CancellationToken ct = default)
    {
        Result<EducationalDiagnosis> found = await diagnoses.FindAsSupervisorAsync(query.EducationalDiagnosisId, DiagnosisErrors.SectionSupervisorOnly, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        StudentSummary student = (await students.GetAsync([found.Value!.StudentId], ct)).Single();
        IReadOnlyList<Guid> members = await careTeam.MemberIdsAsync(student.Id, ct);
        IReadOnlyList<CareTeamCandidate> staff = await careTeam.StaffAsync(student, query.Search, query.Sort, [], ct);
        return Result.Success<IReadOnlyList<SectionAssignee>>(
            [.. staff.Select(s => new SectionAssignee(s.User, s.Specializations, s.Matches, members.Contains(s.User.Id)))]);
    }
}

/// <summary>Gives sections to people. Someone a Supervisor gives one to is on the care team from then on.</summary>
internal sealed class SectionAssignmentWrites(
    DiagnosisDbContext db, DiagnosisAccess access, IStudentDirectory students, IUserDirectory users, CareTeamWrites careTeam, TimeProvider clock)
{
    /// <summary>Gives the section to an active teacher or specialist of the student's branch, or with null keeps it for the
    /// Supervisors. The handler saves.</summary>
    public async Task<Result> GiveAsync(DiagnosisSection section, Guid studentId, Guid? assigneeId, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        if (assigneeId is not { } assignee)
        {
            return section.GiveTo(null, now);
        }

        StudentSummary student = (await students.GetAsync([studentId], ct)).Single();
        if ((await users.GetTeachersAndSpecialistsAsync([student.BranchId], [assignee], ct)).Count == 0)
        {
            return DiagnosisErrors.AssigneeNotStaffOfBranch;
        }

        // Someone who had it and left the care team gets it again.
        bool joined = await careTeam.JoinAsync(studentId, assignee, ct);
        return joined || section.AssigneeId != assignee ? Give(section, studentId, assignee, now) : Result.Success();
    }

    /// <summary>Gives the sections of a re-diagnosis to those who had them. It puts nobody on the care team: who is no longer on
    /// it gets none, and the Supervisors fill it. The handler saves.</summary>
    public async Task GiveAgainAsync(IReadOnlyCollection<(DiagnosisSection Section, Guid? Had)> sections, Guid studentId, CancellationToken ct)
    {
        // Locked before it is asked, so nobody leaves the care team in between.
        Guid[] had = [.. sections.Select(s => s.Had).OfType<Guid>().Distinct().Order()];
        foreach (Guid user in had)
        {
            await careTeam.LockAsync(studentId, user, ct);
        }

        IReadOnlySet<(Guid Student, Guid User)> there = await access.OnCareTeamsAsync([.. had.Select(u => (studentId, u))], ct);
        DateTimeOffset now = clock.GetUtcNow();
        foreach ((DiagnosisSection section, Guid? user) in sections)
        {
            if (user is { } assignee && there.Contains((studentId, assignee)))
            {
                Give(section, studentId, assignee, now);
            }
        }
    }

    private Result Give(DiagnosisSection section, Guid studentId, Guid assignee, DateTimeOffset now)
    {
        Result given = section.GiveTo(assignee, now);
        if (given.IsSuccess && assignee != access.UserId)
        {
            db.Outbox().Enqueue(new SectionAssigned(Guid.CreateVersion7(), now, section.Id, studentId, assignee));
        }

        return given;
    }
}

internal sealed class PickSectionValidator : AbstractValidator<PickSectionCommand>
{
    public PickSectionValidator() => RuleFor(c => c.DisciplineId).NotEmpty();
}

/// <summary>A new section starts with the offered items of its discipline: those of the standard set and those linked to a
/// medical diagnosis, each once.</summary>
internal sealed class PickSectionHandler(
    DiagnosisDbContext db, EducationalDiagnosisReads diagnoses, OfferReads offer, SectionAssignmentWrites assignment, DiagnosisAccess access, TimeProvider clock)
    : ICommandHandler<PickSectionCommand, EducationalDiagnosisItem>
{
    public async Task<Result<EducationalDiagnosisItem>> HandleAsync(PickSectionCommand command, CancellationToken ct = default)
    {
        Result<EducationalDiagnosis> found = await diagnoses.FindToChangeAsync(
            command.EducationalDiagnosisId, command.ExpectedVersion, DiagnosisErrors.SectionSupervisorOnly, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        EducationalDiagnosis diagnosis = found.Value!;
        Guid disciplineId = command.DisciplineId!.Value;
        if (await db.Sections.AnyAsync(s => s.EducationalDiagnosisId == diagnosis.Id && s.DisciplineId == disciplineId, ct))
        {
            return DiagnosisErrors.SectionAlreadyPicked;
        }

        if (await offer.DisciplineAsync(diagnosis.StudentId, disciplineId, ct) is not var (discipline, items))
        {
            return DiagnosisErrors.DisciplineNotOffered;
        }

        IReadOnlySet<Guid> kept = await offer.KeepAsync([disciplineId, .. items.Select(i => i.Id), .. items.Select(i => i.SkillArea.Id)], ct);
        if (!kept.Contains(disciplineId))
        {
            return DiagnosisErrors.DisciplineNotOffered;
        }

        DateTimeOffset now = clock.GetUtcNow();
        var section = DiagnosisSection.Pick(
            diagnosis.Id, discipline, items.Where(i => kept.Contains(i.Id) && kept.Contains(i.SkillArea.Id)), access.UserId, now);
        db.Sections.Add(section);
        Result given = await assignment.GiveAsync(section, diagnosis.StudentId, command.AssigneeId, ct);
        Result reopened = given.IsSuccess ? diagnosis.FollowSections(allSigned: false, now) : given;
        if (reopened.IsFailure)
        {
            return reopened.Error;
        }

        // It may have been Submitted, or the assignee may be back on the care team.
        db.Outbox().Enqueue(new SupervisorWorkChanged(Guid.CreateVersion7(), now, diagnosis.StudentId));
        await db.SaveChangesAsync(ct);
        await db.RenewVersionAsync(diagnosis, ct);
        return await diagnoses.ItemAsync(diagnosis, ct);
    }
}

internal sealed class AssignSectionHandler(DiagnosisDbContext db, SectionReads sections, SectionAssignmentWrites assignment, TimeProvider clock)
    : ICommandHandler<AssignSectionCommand, SectionDetails>
{
    public async Task<Result<SectionDetails>> HandleAsync(AssignSectionCommand command, CancellationToken ct = default)
    {
        Result<FoundSection> found = await sections.FindToChangeAsync(command.Id, SectionRight.Supervise, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Result given = await assignment.GiveAsync(found.Value!.Section, found.Value.Diagnosis.StudentId, command.AssigneeId, ct);
        if (given.IsFailure)
        {
            return given.Error;
        }

        db.Outbox().Enqueue(new SupervisorWorkChanged(Guid.CreateVersion7(), clock.GetUtcNow(), found.Value.Diagnosis.StudentId));
        await db.SaveChangesAsync(ct);
        return await sections.DetailsAsync(found.Value, ct);
    }
}
