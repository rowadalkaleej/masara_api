using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Scope;
using Education.Contracts;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Application.Features.Families;
using Students.Application.Features.Students;
using Students.Contracts;
using Students.Contracts.Enrolments;
using Students.Domain;
using Students.Domain.Enrolments;
using Students.Domain.Scores;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Enrolments;

internal sealed class ListEnrolmentsHandler(StudentsDbContext db, StudentAccess access, EnrolmentReads reads)
    : IQueryHandler<ListEnrolmentsQuery, IReadOnlyList<EnrolmentItem>>
{
    public async Task<Result<IReadOnlyList<EnrolmentItem>>> HandleAsync(ListEnrolmentsQuery query, CancellationToken ct = default)
    {
        if (await access.FindViewableAsync(query.StudentId, ct) is null)
        {
            return StudentsErrors.StudentNotFound;
        }

        List<Enrolment> rows = await db.Enrolments.AsNoTracking().Where(e => e.StudentId == query.StudentId)
            .OrderByDescending(e => e.CreatedAt).ToListAsync(ct);
        return Result.Success(await reads.ItemsAsync(rows, ct));
    }
}

internal sealed class EnrolStudentHandler(
    StudentsDbContext db, StudentAccess access, EnrolmentReads reads, GuardianWrites guardians, SuspensionReads suspensions, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<EnrolStudentCommand, EnrolmentItem>
{
    public async Task<Result<EnrolmentItem>> HandleAsync(EnrolStudentCommand command, CancellationToken ct = default)
    {
        EnrolmentInput i = command.Input;
        Guid year = i.AcademicYearId!.Value;
        bool open = await reads.KeepYearAsync(year, ct);
        await reads.LockEnrolmentsOfAsync(command.StudentId, ct);
        await db.LockStudentStatusAsync(command.StudentId, ct);
        if (await access.FindAsync(command.StudentId, StudentsPermissions.EnrolmentsManage, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        IReadOnlyList<TermSummary> terms = await reads.TermsAsync(year, ct);
        TermSummary? start = i.StartTermId is { } s ? terms.SingleOrDefault(t => t.Id == s) : reads.CurrentTerm(terms);
        if (start is null)
        {
            return StudentsErrors.TermInvalid;
        }

        if (!open)
        {
            return StudentsErrors.YearClosed;
        }

        Result<Guid?> program = await reads.CheckTargetAsync(student.BranchId, year, i.GradeId!.Value, i.GroupId!.Value, i.ProgramId, ct);
        if (program.IsFailure)
        {
            return program.Error;
        }

        if (await reads.OverlapsAsync(student.Id, year, start.Sequence, terms, null, ct))
        {
            return StudentsErrors.EnrolmentOverlap;
        }

        bool comesToTheSchool = !student.Status.IsAtTheSchool();
        if (comesToTheSchool && !await guardians.HasRequiredGuardiansAsync(student.Id, ct))
        {
            return StudentsErrors.GuardianRequired;
        }

        DateTimeOffset now = clock.GetUtcNow();
        var enrolment = Enrolment.Start(student.Id, year, student.BranchId, i.GradeId.Value, i.GroupId.Value, program.Value, start.Id, i.StudySystem, currentUser.UserId, now);
        db.Enrolments.Add(enrolment);
        if (comesToTheSchool)
        {
            student.SetStatus(await suspensions.StatusOfOneAtTheSchoolAsync(student.Id, ct), now);
        }

        db.Outbox().Enqueue(new StudentEnrolled(Guid.CreateVersion7(), now, student.Id, enrolment.Id));
        await db.SaveChangesAsync(ct);
        if (comesToTheSchool)
        {
            // The guardians of a student who had left get their sign-in back.
            await guardians.SyncStudentGuardiansAsync(student.Id, ct);
        }

        return await reads.ItemAsync(enrolment, ct);
    }
}

internal sealed class MoveEnrolmentHandler(StudentsDbContext db, StudentAccess access, EnrolmentReads reads, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<MoveEnrolmentCommand, EnrolmentItem>
{
    public async Task<Result<EnrolmentItem>> HandleAsync(MoveEnrolmentCommand command, CancellationToken ct = default)
    {
        if (await reads.LockedByAsync(command.EnrolmentId, ct) is not { } by)
        {
            return StudentsErrors.EnrolmentNotFound;
        }

        bool open = await reads.KeepYearAsync(by.YearId, ct);
        await reads.KeepStudentsOfAsync([command.EnrolmentId], ct);
        if (await db.Enrolments.SingleOrDefaultAsync(e => e.Id == command.EnrolmentId, ct) is not { } current
            || await access.FindAsync(current.StudentId, StudentsPermissions.EnrolmentsManage, ct) is null)
        {
            return StudentsErrors.EnrolmentNotFound;
        }

        if (current.Status != EnrolmentStatus.Enrolled)
        {
            return StudentsErrors.EnrolmentEnded;
        }

        IReadOnlyList<TermSummary> terms = await reads.TermsAsync(current.AcademicYearId, ct);
        TermSummary? from = command.FromTermId is { } f ? terms.SingleOrDefault(t => t.Id == f) : reads.CurrentTerm(terms);
        TermSummary? first = terms.SingleOrDefault(t => t.Id == current.StartTermId);
        if (from is null || first is null || from.Sequence < first.Sequence)
        {
            return StudentsErrors.TermInvalid;
        }

        if (!open)
        {
            return StudentsErrors.YearClosed;
        }

        Guid grade = command.GradeId ?? current.GradeId;
        Result<Guid?> program = await reads.CheckTargetAsync(current.BranchId, current.AcademicYearId, grade, command.GroupId ?? current.GroupId,
            command.ProgramId ?? (command.GradeId is null ? current.ProgramId : null), ct);
        if (program.IsFailure)
        {
            return program.Error;
        }

        DateTimeOffset now = clock.GetUtcNow();
        Enrolment result;
        if (from.Sequence == first.Sequence)
        {
            current.Correct(grade, command.GroupId ?? current.GroupId, program.Value);
            result = current;
        }
        else
        {
            current.End(terms.Last(t => t.Sequence < from.Sequence).Id, EnrolmentStatus.Moved);
            result = Enrolment.Start(current.StudentId, current.AcademicYearId, current.BranchId, grade, command.GroupId ?? current.GroupId, program.Value,
                from.Id, current.StudySystem, currentUser.UserId, now);
            db.Enrolments.Add(result);
        }

        db.Outbox().Enqueue(new StudentMoved(Guid.CreateVersion7(), now, current.StudentId, result.Id, null, current.BranchId));
        await db.SaveChangesAsync(ct);
        return await reads.ItemAsync(result, ct);
    }
}

internal sealed class WithdrawEnrolmentHandler(
    StudentsDbContext db, StudentAccess access, EnrolmentReads reads, GuardianWrites guardians, TimeProvider clock)
    : ICommandHandler<WithdrawEnrolmentCommand, EnrolmentItem>
{
    public async Task<Result<EnrolmentItem>> HandleAsync(WithdrawEnrolmentCommand command, CancellationToken ct = default)
    {
        if (await reads.LockedByAsync(command.EnrolmentId, ct) is not { } by)
        {
            return StudentsErrors.EnrolmentNotFound;
        }

        bool open = await reads.KeepYearAsync(by.YearId, ct);
        await reads.LockEnrolmentsOfAsync(by.StudentId, ct);
        await db.LockStudentStatusAsync(by.StudentId, ct);
        if (await db.Enrolments.SingleOrDefaultAsync(e => e.Id == command.EnrolmentId, ct) is not { } current
            || await access.FindAsync(current.StudentId, StudentsPermissions.EnrolmentsManage, ct) is not { } student)
        {
            return StudentsErrors.EnrolmentNotFound;
        }

        if (current.Status != EnrolmentStatus.Enrolled)
        {
            return StudentsErrors.EnrolmentEnded;
        }

        IReadOnlyList<TermSummary> terms = await reads.TermsAsync(current.AcademicYearId, ct);
        TermSummary? last = command.LastTermId is { } l ? terms.SingleOrDefault(t => t.Id == l) : reads.CurrentTerm(terms);
        TermSummary? first = terms.SingleOrDefault(t => t.Id == current.StartTermId);
        if (last is null || first is null || last.Sequence < first.Sequence)
        {
            return StudentsErrors.TermInvalid;
        }

        if (!open)
        {
            return StudentsErrors.YearClosed;
        }

        current.End(last.Id, EnrolmentStatus.Withdrawn);
        if (await reads.IsEnrolledElsewhereAsync(current.StudentId, current.Id, ct))
        {
            // The student has not left: only this enrolment ends.
            await db.SaveChangesAsync(ct);
            return await reads.ItemAsync(current, ct);
        }

        DateTimeOffset now = clock.GetUtcNow();
        student.SetStatus(StudentStatus.Withdrawn, now);
        db.Outbox().Enqueue(new StudentWithdrawn(Guid.CreateVersion7(), now, student.Id, current.Id));
        await db.SaveChangesAsync(ct);
        await guardians.SyncStudentGuardiansAsync(student.Id, ct);
        return await reads.ItemAsync(current, ct);
    }
}

/// <summary>Moves a student to another branch (Platform permission): a new enrolment starts in the new branch's group, and no other one of the year covers a term of it any
/// more, whether it runs or ended before. One that started earlier ends at the term before, and the marks and levels of the later terms go to the new one. One that started in
/// that term or later is replaced: its marks, levels and year result go to the new one.</summary>
internal sealed class TransferStudentHandler(
    StudentsDbContext db, IScopeContext scope, IEducationDirectory education, EnrolmentReads reads, GuardianWrites guardians, SuspensionReads suspensions,
    ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<TransferStudentCommand, EnrolmentItem>
{
    public async Task<Result<EnrolmentItem>> HandleAsync(TransferStudentCommand command, CancellationToken ct = default)
    {
        // Only which year is current is read before the locks. When that year is still open after it, it is still the current one.
        Guid? current = await education.GetCurrentYearAsync(ct);
        bool open = current is { } id && await education.KeepYearAsync(id, ct);
        await reads.LockEnrolmentsOfAsync(command.StudentId, ct);
        await db.LockStudentStatusAsync(command.StudentId, ct);
        if (!await scope.HoldsOrganizationWideAsync(StudentsPermissions.Transfer, ct))
        {
            return StudentsErrors.TransferNotAllowed;
        }

        if (await db.Students.SingleOrDefaultAsync(s => s.Id == command.StudentId, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        if (student.BranchId == command.ToBranchId)
        {
            return StudentsErrors.SameBranch;
        }

        if (!await scope.IsBranchActiveAsync(command.ToBranchId, ct))
        {
            return StudentsErrors.BranchInvalid;
        }

        if (current is not { } year || !open)
        {
            return StudentsErrors.YearClosed;
        }

        IReadOnlyList<TermSummary> terms = await reads.TermsAsync(year, ct);
        TermSummary? from = command.FromTermId is { } f ? terms.SingleOrDefault(t => t.Id == f) : reads.CurrentTerm(terms);
        if (from is null)
        {
            return StudentsErrors.TermInvalid;
        }

        Result<Guid?> program = await reads.CheckTargetAsync(command.ToBranchId, year, command.GradeId!.Value, command.GroupId!.Value, command.ProgramId, ct);
        if (program.IsFailure)
        {
            return program.Error;
        }

        bool comesToTheSchool = !student.Status.IsAtTheSchool();
        if (comesToTheSchool && !await guardians.HasRequiredGuardiansAsync(student.Id, ct))
        {
            return StudentsErrors.GuardianRequired;
        }

        var seq = terms.ToDictionary(t => t.Id, t => t.Sequence);
        Guid fromBranch = student.BranchId;
        // The year is open: a completed enrolment in it is one that runs again as soon as the reopening of the year is handled.
        List<Enrolment> ofYear = [.. (await db.Enrolments.Where(e => e.StudentId == student.Id && e.AcademicYearId == year).ToListAsync(ct)).LastFirst()];
        Enrolment? running = ofYear.FirstOrDefault(e => e.Status is EnrolmentStatus.Enrolled or EnrolmentStatus.Completed);
        List<Enrolment> covered = [.. ofYear.Where(e => (e.EndTermId is { } end ? seq.GetValueOrDefault(end, int.MaxValue) : int.MaxValue) >= from.Sequence)];
        List<Enrolment> replaced = [.. covered.Where(e => seq.GetValueOrDefault(e.StartTermId) >= from.Sequence)];
        foreach (Enrolment e in covered.Except(replaced))
        {
            e.EndBeforeAnother(terms.Last(t => t.Sequence < from.Sequence).Id);
        }

        DateTimeOffset now = clock.GetUtcNow();
        student.MoveToBranch(command.ToBranchId);
        var enrolment = Enrolment.Start(student.Id, year, command.ToBranchId, command.GradeId.Value, command.GroupId.Value, program.Value, from.Id,
            running?.StudySystem, currentUser.UserId, now);
        db.Enrolments.Add(enrolment);
        if (covered.Count > 0)
        {
            await TakeAlongAsync(covered, replaced, [.. terms.Where(t => t.Sequence >= from.Sequence).Select(t => t.Id)], enrolment, ct);
        }

        if (comesToTheSchool)
        {
            student.SetStatus(await suspensions.StatusOfOneAtTheSchoolAsync(student.Id, ct), now);
        }

        db.Outbox().Enqueue(new StudentMoved(Guid.CreateVersion7(), now, student.Id, enrolment.Id, fromBranch, command.ToBranchId));
        await db.SaveChangesAsync(ct);
        if (comesToTheSchool)
        {
            // The guardians of a student who had left get their sign-in back.
            await guardians.SyncStudentGuardiansAsync(student.Id, ct);
        }

        return await reads.ItemAsync(enrolment, ct);
    }

    /// <summary>Puts on the new enrolment what is saved for its terms on those that it covers, and removes the ones that it replaces, whose year result goes along too. The database
    /// deletes whatever still hangs on an enrolment when that goes, so everything has moved, in the database too, before it does.</summary>
    /// <param name="covered">In the order of <see cref="EnrolmentQueries.LastFirst"/>.</param>
    private async Task TakeAlongAsync(List<Enrolment> covered, List<Enrolment> replaced, Guid[] termIds, Enrolment enrolment, CancellationToken ct)
    {
        Guid[] ids = [.. covered.Select(e => e.Id)];
        Guid[] gone = [.. replaced.Select(e => e.Id)];
        await reads.LockForReplacingAsync(ids, ct);
        GoAlong(await db.Scores.Where(s => gone.Contains(s.EnrolmentId) || ids.Contains(s.EnrolmentId) && termIds.Contains(s.TermId)).ToListAsync(ct),
            s => (s.GradeSubjectId, s.ComponentId));
        GoAlong(await db.TermLevels.Where(l => gone.Contains(l.EnrolmentId) || ids.Contains(l.EnrolmentId) && termIds.Contains(l.TermId)).ToListAsync(ct),
            l => (l.GradeSubjectId, l.TermId, l.Period));

        foreach (YearResult result in await db.YearResults.Where(r => gone.Contains(r.EnrolmentId)).ToListAsync(ct))
        {
            result.GoAlongTo(enrolment.Id);
        }

        await db.SaveChangesAsync(ct);
        db.Enrolments.RemoveRange(replaced);

        // Enrolments of one student do not overlap, except in data from before. Then two entries can have the same place on the new one, and the first of these enrolments counts.
        void GoAlong<TEntry, TPlace>(List<TEntry> entries, Func<TEntry, TPlace> place)
            where TEntry : ScoreEntryBase
        {
            foreach (IGrouping<TPlace, TEntry> same in entries.OrderBy(e => Array.IndexOf(ids, e.EnrolmentId)).GroupBy(place))
            {
                same.First().GoAlongTo(enrolment.Id);
                db.RemoveRange(same.Skip(1));
            }
        }
    }
}

internal sealed class ListEnrolmentGroupsHandler(StudentsDbContext db, IEducationDirectory education)
    : IQueryHandler<ListEnrolmentGroupsQuery, IReadOnlyList<EnrolmentGroupOption>>
{
    public async Task<Result<IReadOnlyList<EnrolmentGroupOption>>> HandleAsync(ListEnrolmentGroupsQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<GroupSummary> groups = await education.GetGroupsByBranchAsync(query.BranchId, query.AcademicYearId, ct);
        Guid[] ids = [.. groups.Select(g => g.Id)];
        Dictionary<Guid, int> counts = await db.Enrolments.Where(e => ids.Contains(e.GroupId) && e.Status == EnrolmentStatus.Enrolled)
            .GroupBy(e => e.GroupId).Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return Result.Success<IReadOnlyList<EnrolmentGroupOption>>(
            [.. groups.Select(g => new EnrolmentGroupOption(g.Id, g.Code, g.NameAr, g.NameEn, g.GradeId, g.ProgramId, g.Status, g.Capacity, counts.GetValueOrDefault(g.Id)))]);
    }
}

internal sealed class EnrolStudentValidator : AbstractValidator<EnrolStudentCommand>
{
    public EnrolStudentValidator()
    {
        RuleFor(c => c.Input).NotNull();
        RuleFor(c => c.Input.AcademicYearId).NotEmpty().When(c => c.Input is not null);
        RuleFor(c => c.Input.GradeId).NotEmpty().When(c => c.Input is not null);
        RuleFor(c => c.Input.GroupId).NotEmpty().When(c => c.Input is not null);
        RuleFor(c => c.Input.StudySystem).MaximumLength(Enrolment.StudySystemMaxLength).When(c => c.Input is not null);
    }
}

internal sealed class TransferStudentValidator : AbstractValidator<TransferStudentCommand>
{
    public TransferStudentValidator()
    {
        RuleFor(c => c.ToBranchId).NotEmpty();
        RuleFor(c => c.GradeId).NotEmpty();
        RuleFor(c => c.GroupId).NotEmpty();
    }
}
