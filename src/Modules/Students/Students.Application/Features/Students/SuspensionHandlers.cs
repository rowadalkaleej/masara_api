using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Identity.Contracts.Parents;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Application.Features.Families;
using Students.Contracts;
using Students.Contracts.Families;
using Students.Contracts.Students;
using Students.Domain;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Students;

// Suspending raises no event, and lifting only for who was linked meanwhile: the staff go on as before, and the guardians are told of neither.

internal sealed class SuspensionReads(StudentsDbContext db)
{
    /// <summary>What Active comes to for this student: Suspended while a suspension stands. After <see cref="StudentRows.LockStudentStatusAsync"/>.</summary>
    public async Task<StudentStatus> StatusOfOneAtTheSchoolAsync(Guid studentId, CancellationToken ct) =>
        await db.Suspensions.AnyAsync(s => s.StudentId == studentId && s.EndedAt == null, ct) ? StudentStatus.Suspended : StudentStatus.Active;
}

internal sealed class SuspendStudentValidator : AbstractValidator<SuspendStudentCommand>
{
    public SuspendStudentValidator() => RuleFor(c => c.Reason).NotEmpty().MaximumLength(StudentSuspension.ReasonMaxLength);
}

internal sealed class SuspendStudentHandler(
    StudentsDbContext db, StudentAccess access, StudentReads reads, GuardianWrites guardians, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<SuspendStudentCommand, StudentDetails>
{
    public async Task<Result<StudentDetails>> HandleAsync(SuspendStudentCommand command, CancellationToken ct = default)
    {
        await db.LockStudentStatusAsync(command.StudentId, ct);
        if (await access.FindAsync(command.StudentId, StudentsPermissions.StudentsSuspend, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        if (student.Status != StudentStatus.Active)
        {
            return student.Status == StudentStatus.Suspended ? StudentsErrors.AlreadySuspended : StudentsErrors.SuspensionNotActive;
        }

        DateTimeOffset now = clock.GetUtcNow();
        student.SetStatus(StudentStatus.Suspended, now);
        db.Suspensions.Add(new StudentSuspension
        {
            StudentId = student.Id,
            Reason = command.Reason!.Trim(),
            SuspendedAt = now,
            SuspendedBy = currentUser.UserId,
        });
        await db.SaveChangesAsync(ct);
        await guardians.SyncStudentGuardiansAsync(student.Id, ct);
        return await reads.DetailsAsync(student, ct);
    }
}

internal sealed class LiftSuspensionHandler(
    StudentsDbContext db, StudentAccess access, StudentReads reads, GuardianWrites guardians, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<LiftSuspensionCommand, StudentDetails>
{
    public async Task<Result<StudentDetails>> HandleAsync(LiftSuspensionCommand command, CancellationToken ct = default)
    {
        await db.LockStudentStatusAsync(command.StudentId, ct);
        if (await access.FindAsync(command.StudentId, StudentsPermissions.StudentsSuspend, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        if (await db.Suspensions.SingleOrDefaultAsync(s => s.StudentId == student.Id && s.EndedAt == null, ct) is not { } standing)
        {
            return StudentsErrors.NotSuspended;
        }

        DateTimeOffset now = clock.GetUtcNow();
        standing.End(currentUser.UserId, now);
        if (student.Status == StudentStatus.Suspended)
        {
            student.SetStatus(StudentStatus.Active, now);
        }

        if (student.Status == StudentStatus.Applicant || student.Status.IsAtTheSchool())
        {
            // Nobody told them when they were linked. Of a student who left there is nothing to open.
            foreach (Guid linked in await db.Guardians.Where(g => g.StudentId == student.Id && g.HasAccess && g.CreatedAt >= standing.SuspendedAt)
                .Select(g => g.UserId).ToListAsync(ct))
            {
                db.Outbox().Enqueue(new ParentLinked(Guid.CreateVersion7(), now, student.Id, linked, HasAccess: true));
            }
        }

        await db.SaveChangesAsync(ct);
        await guardians.SyncStudentGuardiansAsync(student.Id, ct);
        return await reads.DetailsAsync(student, ct);
    }
}

internal sealed class ListSuspensionsHandler(
    StudentsDbContext db, StudentAccess access, IUserDirectory users, IVisibleUsers visible, ILinkedGuardians guardians)
    : IQueryHandler<ListSuspensionsQuery, IReadOnlyList<SuspensionItem>>
{
    public async Task<Result<IReadOnlyList<SuspensionItem>>> HandleAsync(ListSuspensionsQuery query, CancellationToken ct = default)
    {
        if (await access.FindViewableAsync(query.StudentId, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        List<StudentSuspension> rows = await db.Suspensions.AsNoTracking().Where(s => s.StudentId == query.StudentId)
            .OrderByDescending(s => s.SuspendedAt).ThenByDescending(s => s.Id).ToListAsync(ct);
        Guid[] people = [.. rows.SelectMany(s => new[] { s.SuspendedBy, s.EndedBy }).OfType<Guid>().Distinct()];
        IReadOnlySet<Guid> known = await visible.AmongAsync(student.BranchId, people, await guardians.AmongAsync(people, ct), ct);
        var names = (await users.GetManyAsync(known, ct)).ToDictionary(u => u.Id, u => u.FullName);
        return Result.Success<IReadOnlyList<SuspensionItem>>(rows.ConvertAll(s => new SuspensionItem(
            s.Id, s.Reason, s.SuspendedAt, NameOf(s.SuspendedBy), s.EndedAt, NameOf(s.EndedBy),
            IsHidden(s.SuspendedBy), IsHidden(s.EndedBy))));

        string? NameOf(Guid? user) => user is { } id ? names.GetValueOrDefault(id) : null;
        bool IsHidden(Guid? user) => user is { } id && !names.ContainsKey(id);
    }
}
