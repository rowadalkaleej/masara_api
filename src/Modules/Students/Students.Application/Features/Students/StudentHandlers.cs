using BuildingBlocks;
using BuildingBlocks.Behaviors;
using BuildingBlocks.Files;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Pagination;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;
using Students.Contracts;
using Students.Contracts.Students;
using Students.Domain;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Students;

/// <summary>Reads shared by the student handlers.</summary>
internal sealed class StudentReads(StudentsDbContext db)
{
    public async Task<StudentDetails> DetailsAsync(Student student, CancellationToken ct) =>
        student.ToDetails(await PreviousSchoolsAsync(student.Id, ct));

    public async Task<IReadOnlyList<PreviousSchoolItem>> PreviousSchoolsAsync(Guid studentId, CancellationToken ct) =>
        [.. (await db.PreviousSchools.AsNoTracking().Where(p => p.StudentId == studentId).OrderBy(p => p.Sequence).ToListAsync(ct)).Select(p => p.ToItem())];

    /// <summary>Null when the lists hold the ids, else the error.</summary>
    public async Task<Error?> CheckListsAsync(StudentPersonal p, CancellationToken ct)
    {
        if (!await db.Nationalities.AnyAsync(n => n.Id == p.NationalityId && n.IsActive, ct))
        {
            return StudentsErrors.NationalityInvalid;
        }

        return p.BirthCountryId is { } country && !await db.Nationalities.AnyAsync(n => n.Id == country, ct)
            ? StudentsErrors.NationalityInvalid
            : null;
    }

    public Task<bool> IdNumberTakenAsync(string idNumber, Guid? exceptId, CancellationToken ct)
    {
        string id = idNumber.Trim();
        return db.Students.AnyAsync(s => s.IdNumber == id && s.Id != exceptId, ct);
    }

    public static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}

internal sealed class ListStudentsHandler(StudentsDbContext db) : IQueryHandler<ListStudentsQuery, PageResponse<StudentListItem>>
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

        if (query.Search?.Trim() is { Length: > 0 } search)
        {
            string pattern = "%" + search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            rows = rows.Where(s => EF.Functions.ILike(s.FullNameAr, pattern) || s.FullNameEn != null && EF.Functions.ILike(s.FullNameEn, pattern)
                || EF.Functions.ILike(s.StudentNumber, pattern) || s.IdNumber == search);
        }

        int total = await rows.CountAsync(ct);
        (int page, int size) = PageResponse<StudentListItem>.Normalize(query.Page, query.PageSize);
        if (!PageWindow.TrySkip(page, size, out int skip))
        {
            return PageResponse<StudentListItem>.Empty(page, size, total);
        }

        List<Student> pageRows = await rows.OrderBy(s => s.FullNameAr).ThenBy(s => s.Id).Skip(skip).Take(size).ToListAsync(ct);
        return new PageResponse<StudentListItem>([.. pageRows.Select(s => s.ToListItem())], page, size, total);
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
internal sealed class RegisterStudentHandler(StudentsDbContext db, StudentReads reads, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<RegisterStudentCommand, StudentDetails>
{
    public async Task<Result<StudentDetails>> HandleAsync(RegisterStudentCommand command, CancellationToken ct = default)
    {
        StudentPersonal personal = command.Student.ToPersonal();
        if (await reads.CheckListsAsync(personal, ct) is { } listError)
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
        db.Students.Add(student);
        db.Outbox().Enqueue(new StudentRegistered(Guid.CreateVersion7(), now, student.Id, student.BranchId));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (StudentReads.IsUniqueViolation(ex))
        {
            return StudentsErrors.IdNumberTaken;
        }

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

        if (await reads.CheckListsAsync(personal, ct) is { } listError)
        {
            return listError;
        }

        student.Update(personal);
        db.Outbox().Enqueue(new StudentFileChanged(Guid.CreateVersion7(), clock.GetUtcNow(), student.Id, "personal"));
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(student, ct);
    }
}

internal sealed class SetStudentStatusHandler(StudentsDbContext db, StudentAccess access, StudentReads reads, TimeProvider clock)
    : ICommandHandler<SetStudentStatusCommand, StudentDetails>
{
    public async Task<Result<StudentDetails>> HandleAsync(SetStudentStatusCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.Id, StudentsPermissions.StudentsManage, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        StudentStatus status = StudentMapping.Parse<StudentStatus>(command.Status);
        if (student.Status != status)
        {
            student.SetStatus(status);
            db.Outbox().Enqueue(new StudentFileChanged(Guid.CreateVersion7(), clock.GetUtcNow(), student.Id, "status"));
            await db.SaveChangesAsync(ct);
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
