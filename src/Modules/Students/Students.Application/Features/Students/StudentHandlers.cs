using BuildingBlocks;
using BuildingBlocks.Behaviors;
using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Pagination;
using Education.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;
using Students.Application.Features.Enrolments;
using Students.Application.Features.Families;
using Students.Contracts;
using Students.Contracts.Students;
using Students.Domain;
using Students.Domain.Enrolments;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Students;

/// <summary>Reads shared by the student handlers.</summary>
internal sealed class StudentReads(StudentsDbContext db, IEducationDirectory education)
{
    public async Task<StudentDetails> DetailsAsync(Student student, CancellationToken ct) =>
        student.ToDetails(await PreviousSchoolsAsync(student.Id, ct));

    public async Task<IReadOnlyList<PreviousSchoolItem>> PreviousSchoolsAsync(Guid studentId, CancellationToken ct) =>
        [.. (await db.PreviousSchools.AsNoTracking().Where(p => p.StudentId == studentId).OrderBy(p => p.Sequence).ToListAsync(ct)).Select(p => p.ToItem())];

    /// <summary>Null when the list offers the nationality and the birth country, or the student has them already, else the error.</summary>
    /// <param name="current">The student whose data is changed, or null for a new one.</param>
    public async Task<Error?> CheckListsAsync(StudentPersonal p, Student? current, CancellationToken ct)
    {
        HashSet<Guid> chosen = [];
        if (p.NationalityId != current?.NationalityId)
        {
            chosen.Add(p.NationalityId);
        }

        if (p.BirthCountryId is { } country && country != current?.BirthCountryId)
        {
            chosen.Add(country);
        }

        return chosen.Count == 0 || await db.Nationalities.CountAsync(n => chosen.Contains(n.Id) && n.IsActive, ct) == chosen.Count
            ? null
            : StudentsErrors.NationalityInvalid;
    }

    public Task<bool> IdNumberTakenAsync(string idNumber, Guid? exceptId, CancellationToken ct)
    {
        string id = idNumber.Trim();
        return db.Students.AnyAsync(s => s.IdNumber == id && s.Id != exceptId, ct);
    }

    /// <summary>A page of students with the grade and group of their enrolment in the year (<see cref="EnrolmentQueries.RunningOrCompleted"/>).</summary>
    public async Task<PageResponse<StudentListItem>> PageAsync(
        IQueryable<Student> rows, string? search, string? sort, int page, int pageSize, Guid? yearId, CancellationToken ct)
    {
        if (search?.Trim() is { Length: > 0 } text)
        {
            string pattern = "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            rows = rows.Where(s => EF.Functions.ILike(s.FullNameAr, pattern) || s.FullNameEn != null && EF.Functions.ILike(s.FullNameEn, pattern)
                || EF.Functions.ILike(s.StudentNumber, pattern) || s.IdNumber == text);
        }

        int total = await rows.CountAsync(ct);
        (int p, int size) = PageResponse<StudentListItem>.Normalize(page, pageSize);
        if (!PageWindow.TrySkip(p, size, out int skip))
        {
            return PageResponse<StudentListItem>.Empty(p, size, total);
        }

        List<Student> pageRows = await rows.OrderBy(PersonSort.Column<Student>(sort, s => s.FullNameAr, s => s.FullNameEn)).ThenBy(s => s.Id)
            .Skip(skip).Take(size).ToListAsync(ct);
        Guid[] ids = [.. pageRows.Select(s => s.Id)];
        Guid? year = yearId ?? await education.GetCurrentYearAsync(ct);
        var ofYear = (await db.Enrolments.AsNoTracking()
            .Where(e => ids.Contains(e.StudentId) && e.AcademicYearId == year).RunningOrCompleted().ToListAsync(ct))
            .GroupBy(e => e.StudentId).ToDictionary(x => x.Key, x => x.LastOfYear());
        var grades = (await education.GetGradesAsync(ofYear.Values.Select(e => e.GradeId), ct)).ToDictionary(g => g.Id);
        var groups = (await education.GetGroupsAsync(ofYear.Values.Select(e => e.GroupId), ct)).ToDictionary(g => g.Id);
        return new PageResponse<StudentListItem>([.. pageRows.Select(s =>
        {
            StudentListItem item = s.ToListItem();
            if (!ofYear.TryGetValue(s.Id, out Enrolment? e))
            {
                return item;
            }

            StructureSummary? g = grades.GetValueOrDefault(e.GradeId);
            GroupSummary? gr = groups.GetValueOrDefault(e.GroupId);
            return item with { GradeId = e.GradeId, GradeNameAr = g?.NameAr, GradeNameEn = g?.NameEn, GroupId = e.GroupId, GroupNameAr = gr?.NameAr, GroupNameEn = gr?.NameEn };
        })], p, size, total);
    }

    public static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}

internal sealed class ListStudentsHandler(StudentsDbContext db, StudentReads reads, IEducationDirectory education)
    : IQueryHandler<ListStudentsQuery, PageResponse<StudentListItem>>
{
    public async Task<Result<PageResponse<StudentListItem>>> HandleAsync(ListStudentsQuery query, CancellationToken ct = default)
    {
        IQueryable<Student> rows = db.Students.AsNoTracking().Where(s => s.BranchId == query.BranchId);
        if (query.Status is { } status)
        {
            if (!StudentMapping.TryParse(status, out StudentStatus st))
            {
                return Error.BadRequest("validation.invalid", "Unknown status.");
            }

            rows = rows.Where(s => s.Status == st);
        }

        if (query.GradeId is not null || query.GroupId is not null)
        {
            Guid? year = query.AcademicYearId ?? await education.GetCurrentYearAsync(ct);
            IQueryable<Enrolment> ofYear = db.Enrolments.RunningOrCompleted().Where(e => e.AcademicYearId == year);
            if (query.GradeId is { } grade)
            {
                ofYear = ofYear.Where(e => e.GradeId == grade);
            }

            if (query.GroupId is { } group)
            {
                ofYear = ofYear.Where(e => e.GroupId == group);
            }

            rows = rows.Where(s => ofYear.Any(e => e.StudentId == s.Id));
        }

        return await reads.PageAsync(rows, query.Search, query.Sort, query.Page, query.PageSize, query.AcademicYearId, ct);
    }
}

internal sealed class ListAssignedStudentsHandler(StudentsDbContext db, StudentAccess access, StudentReads reads)
    : IQueryHandler<ListAssignedStudentsQuery, PageResponse<StudentListItem>>
{
    public async Task<Result<PageResponse<StudentListItem>>> HandleAsync(ListAssignedStudentsQuery query, CancellationToken ct = default)
    {
        Guid[] ids = [.. await access.AssignedStudentIdsAsync(query.BranchId, ct)];
        IQueryable<Student> rows = db.Students.AsNoTracking().Where(s => s.BranchId == query.BranchId && ids.Contains(s.Id));
        if (query.GroupId is { } group)
        {
            rows = rows.Where(s => db.Enrolments.Any(e => e.StudentId == s.Id && e.GroupId == group && e.Status == EnrolmentStatus.Enrolled));
        }

        return await reads.PageAsync(rows, query.Search, query.Sort, query.Page, query.PageSize, null, ct);
    }
}

internal sealed class GetStudentHandler(StudentAccess access, StudentReads reads) : IQueryHandler<GetStudentQuery, StudentDetails>
{
    public async Task<Result<StudentDetails>> HandleAsync(GetStudentQuery query, CancellationToken ct = default) =>
        await access.FindViewableAsync(query.Id, ct) is { } student
            ? await reads.DetailsAsync(student, ct)
            : StudentsErrors.StudentNotFound;
}

/// <summary>Registers a student (S12: the ID number is required and unique; the student number follows it).</summary>
internal sealed class RegisterStudentHandler(StudentsDbContext db, StudentReads reads, GuardianWrites guardians, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<RegisterStudentCommand, StudentDetails>
{
    public async Task<Result<StudentDetails>> HandleAsync(RegisterStudentCommand command, CancellationToken ct = default)
    {
        StudentPersonal personal = command.Student.ToPersonal();
        if (await reads.CheckListsAsync(personal, null, ct) is { } listError)
        {
            return listError;
        }

        if (await reads.IdNumberTakenAsync(personal.IdNumber, null, ct))
        {
            return StudentsErrors.IdNumberTaken;
        }

        StudentStatus status = command.Status is null ? StudentStatus.Applicant : StudentMapping.Parse<StudentStatus>(command.Status);
        DateTimeOffset now = clock.GetUtcNow();
        var student = Student.Register(command.BranchId, personal, status, currentUser.UserId, now);
        IReadOnlyList<Contracts.Families.NewGuardianInput> given = command.Guardians ?? [];
        if (status == StudentStatus.Active && given.Count == 0)
        {
            return StudentsErrors.GuardianRequired;
        }

        db.Students.Add(student);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (StudentReads.IsUniqueViolation(ex))
        {
            return StudentsErrors.IdNumberTaken;
        }

        // The primary guardian first, so the rules see the student's first parent as the primary one. The command
        // runs in one transaction: a guardian that fails rolls the whole registration back.
        List<Guid> toSync = [];
        foreach (Contracts.Families.NewGuardianInput guardian in given.OrderByDescending(g => g.Link?.IsPrimary == true))
        {
            Result<LinkedGuardian> linked = await guardians.LinkAsync(student, guardian, ct);
            if (linked.IsFailure)
            {
                return linked.Error;
            }

            if (linked.Value!.HasToBeSynced)
            {
                toSync.Add(linked.Value.Guardian.UserId);
            }
        }

        // All at once, because the locks of several guardians are taken in one order.
        await guardians.SyncAccessAsync(toSync, ct);

        if (status == StudentStatus.Active && !await guardians.HasRequiredGuardiansAsync(student.Id, ct))
        {
            return StudentsErrors.GuardianRequired;
        }

        // Raised after the guardians are linked, so the message reaches them (review fix).
        db.Outbox().Enqueue(new StudentRegistered(Guid.CreateVersion7(), now, student.Id, student.BranchId));
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(student, ct);
    }
}

internal sealed class UpdateStudentHandler(StudentsDbContext db, StudentAccess access, StudentReads reads, TimeProvider clock)
    : ICommandHandler<UpdateStudentCommand, StudentDetails>
{
    public async Task<Result<StudentDetails>> HandleAsync(UpdateStudentCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.Id, StudentsPermissions.StudentsManage, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        if (command.ExpectedVersion is { } v && v != student.Version)
        {
            return BuildingBlocks.Concurrency.ConcurrencyErrors.Conflict;
        }

        StudentPersonal personal = command.Student.ToPersonal();
        if (!string.Equals(personal.IdNumber.Trim(), student.IdNumber, StringComparison.Ordinal) || personal.IdType != student.IdType)
        {
            return StudentsErrors.IdChangeNeedsCode;
        }

        if (await reads.CheckListsAsync(personal, student, ct) is { } listError)
        {
            return listError;
        }

        student.Update(personal);
        db.Outbox().Enqueue(new StudentFileChanged(Guid.CreateVersion7(), clock.GetUtcNow(), student.Id, "personal"));
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(student, ct);
    }
}

internal sealed class SetStudentStatusHandler(
    StudentsDbContext db, StudentAccess access, StudentReads reads, GuardianWrites guardians, SuspensionReads suspensions, TimeProvider clock)
    : ICommandHandler<SetStudentStatusCommand, StudentDetails>
{
    public async Task<Result<StudentDetails>> HandleAsync(SetStudentStatusCommand command, CancellationToken ct = default)
    {
        await db.LockStudentStatusAsync(command.Id, ct);
        if (await access.FindAsync(command.Id, StudentsPermissions.StudentsManage, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        StudentStatus status = StudentMapping.Parse<StudentStatus>(command.Status);
        if (student.Status == StudentStatus.Suspended && status is StudentStatus.Applicant or StudentStatus.Active)
        {
            return StudentsErrors.LiftSuspensionFirst;
        }

        if (status == StudentStatus.Active && student.Status != status && !await guardians.HasRequiredGuardiansAsync(student.Id, ct))
        {
            return StudentsErrors.GuardianRequired;
        }

        if (status == StudentStatus.Active)
        {
            status = await suspensions.StatusOfOneAtTheSchoolAsync(student.Id, ct);
        }

        if (student.Status != status)
        {
            DateTimeOffset now = clock.GetUtcNow();
            student.SetStatus(status, now);
            db.Outbox().Enqueue(new StudentFileChanged(Guid.CreateVersion7(), now, student.Id, StudentFileChanged.Status));
            await db.SaveChangesAsync(ct);
            await guardians.SyncStudentGuardiansAsync(student.Id, ct);
        }

        return await reads.DetailsAsync(student, ct);
    }
}

internal sealed class SetStudentPhotoHandler(StudentsDbContext db, StudentAccess access, StudentReads reads, IFileStorage files, AfterCommit afterCommit, TimeProvider clock)
    : ICommandHandler<SetStudentPhotoCommand, StudentDetails>
{
    public async Task<Result<StudentDetails>> HandleAsync(SetStudentPhotoCommand command, CancellationToken ct = default)
    {
        if (command.Content.Length > SetStudentPhotoCommand.MaxBytes)
        {
            return StudentsErrors.ImageTooLarge;
        }

        if (ImageContentSniffer.Detect(command.Content.AsSpan(0, Math.Min(command.Content.Length, ImageContentSniffer.HeaderLength))) is not { } contentType)
        {
            return StudentsErrors.ImageType;
        }

        if (await access.FindAsync(command.Id, StudentsPermissions.StudentsManage, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        string? previous = student.PhotoKey;
        using MemoryStream content = new(command.Content, writable: false);
        string key = await files.SaveAsync(content, contentType, ct);
        student.SetPhoto(key);
        db.Outbox().Enqueue(new StudentFileChanged(Guid.CreateVersion7(), clock.GetUtcNow(), student.Id, "photo"));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await files.DeleteAsync(key, CancellationToken.None);
            throw;
        }

        if (previous is not null)
        {
            afterCommit.Add(() => files.DeleteAsync(previous, CancellationToken.None));
        }

        return await reads.DetailsAsync(student, ct);
    }
}

internal sealed class RemoveStudentPhotoHandler(StudentsDbContext db, StudentAccess access, StudentReads reads, IFileStorage files, AfterCommit afterCommit)
    : ICommandHandler<RemoveStudentPhotoCommand, StudentDetails>
{
    public async Task<Result<StudentDetails>> HandleAsync(RemoveStudentPhotoCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.Id, StudentsPermissions.StudentsManage, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        if (student.PhotoKey is { } key)
        {
            student.SetPhoto(null);
            await db.SaveChangesAsync(ct);
            afterCommit.Add(() => files.DeleteAsync(key, CancellationToken.None));
        }

        return await reads.DetailsAsync(student, ct);
    }
}

internal sealed class GetStudentPhotoHandler(StudentAccess access, IFileStorage files) : IQueryHandler<GetStudentPhotoQuery, StudentPhoto>
{
    public async Task<Result<StudentPhoto>> HandleAsync(GetStudentPhotoQuery query, CancellationToken ct = default)
    {
        if (await access.FindViewableAsync(query.Id, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        return student.PhotoKey is { } key && await files.OpenReadAsync(key, ct) is { } file
            ? new StudentPhoto(file.Content, file.ContentType)
            : StudentsErrors.ImageNotFound;
    }
}

internal sealed class ListPreviousSchoolsHandler(StudentAccess access, StudentReads reads) : IQueryHandler<ListPreviousSchoolsQuery, IReadOnlyList<PreviousSchoolItem>>
{
    public async Task<Result<IReadOnlyList<PreviousSchoolItem>>> HandleAsync(ListPreviousSchoolsQuery query, CancellationToken ct = default) =>
        await access.FindViewableAsync(query.StudentId, ct) is null
            ? StudentsErrors.StudentNotFound
            : Result.Success(await reads.PreviousSchoolsAsync(query.StudentId, ct));
}

internal sealed class AddPreviousSchoolHandler(StudentsDbContext db, StudentAccess access, TimeProvider clock) : ICommandHandler<AddPreviousSchoolCommand, PreviousSchoolItem>
{
    public async Task<Result<PreviousSchoolItem>> HandleAsync(AddPreviousSchoolCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.StudentId, StudentsPermissions.StudentsManage, ct) is null)
        {
            return StudentsErrors.StudentNotFound;
        }

        int sequence = await db.PreviousSchools.Where(p => p.StudentId == command.StudentId).Select(p => (int?)p.Sequence).MaxAsync(ct) ?? 0;
        StudentPreviousSchool row = new() { Id = Guid.CreateVersion7(), StudentId = command.StudentId, Sequence = sequence + 1 };
        PreviousSchoolWrites.Apply(row, command.Input);
        db.PreviousSchools.Add(row);
        db.Outbox().Enqueue(new StudentFileChanged(Guid.CreateVersion7(), clock.GetUtcNow(), command.StudentId, "previous_schools"));
        await db.SaveChangesAsync(ct);
        return row.ToItem();
    }
}

internal sealed class UpdatePreviousSchoolHandler(StudentsDbContext db, StudentAccess access, TimeProvider clock) : ICommandHandler<UpdatePreviousSchoolCommand, PreviousSchoolItem>
{
    public async Task<Result<PreviousSchoolItem>> HandleAsync(UpdatePreviousSchoolCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.StudentId, StudentsPermissions.StudentsManage, ct) is null)
        {
            return StudentsErrors.StudentNotFound;
        }

        if (await db.PreviousSchools.SingleOrDefaultAsync(p => p.Id == command.Id && p.StudentId == command.StudentId, ct) is not { } row)
        {
            return StudentsErrors.PreviousSchoolNotFound;
        }

        PreviousSchoolWrites.Apply(row, command.Input);
        db.Outbox().Enqueue(new StudentFileChanged(Guid.CreateVersion7(), clock.GetUtcNow(), command.StudentId, "previous_schools"));
        await db.SaveChangesAsync(ct);
        return row.ToItem();
    }
}

internal sealed class RemovePreviousSchoolHandler(StudentsDbContext db, StudentAccess access, TimeProvider clock) : ICommandHandler<RemovePreviousSchoolCommand>
{
    public async Task<Result> HandleAsync(RemovePreviousSchoolCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.StudentId, StudentsPermissions.StudentsManage, ct) is null)
        {
            return StudentsErrors.StudentNotFound;
        }

        if (await db.PreviousSchools.SingleOrDefaultAsync(p => p.Id == command.Id && p.StudentId == command.StudentId, ct) is not { } row)
        {
            return StudentsErrors.PreviousSchoolNotFound;
        }

        db.PreviousSchools.Remove(row);
        await db.KeepFileChangeAsync(command.StudentId, clock.GetUtcNow(), ct);
        db.Outbox().Enqueue(new StudentFileChanged(Guid.CreateVersion7(), clock.GetUtcNow(), command.StudentId, "previous_schools"));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal static class PreviousSchoolWrites
{
    public static void Apply(StudentPreviousSchool row, PreviousSchoolInput input)
    {
        row.SchoolName = input.SchoolName!.Trim();
        row.Location = Trim(input.Location);
        row.CurriculumType = Trim(input.CurriculumType);
        row.LicenceNumber = Trim(input.LicenceNumber);
        row.Year = Trim(input.Year);
        row.LastGrade = Trim(input.LastGrade);
        row.Average = input.Average;
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
