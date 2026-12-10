using System.Text.RegularExpressions;
using BuildingBlocks.Messaging;
using BuildingBlocks.OneTimeCodes;
using BuildingBlocks.Outbox;
using Identity.Contracts.Parents;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using SharedKernel.People;
using Students.Contracts;
using Students.Contracts.Students;
using Students.Domain;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Students;

// Students plan G3 / H4: the ID number (and so the RA student number) changes only with a one-time code sent to the
// primary guardian's phone, by holders of students.id_number.change in the student's branch.

internal sealed class StudentIdCodes(StudentsDbContext db, IParentAccounts accounts)
{
    public async Task<string?> PrimaryPhoneAsync(Guid studentId, CancellationToken ct)
    {
        Guid? primary = await db.Guardians.AsNoTracking().Where(g => g.StudentId == studentId && g.IsPrimary).Select(g => (Guid?)g.UserId).SingleOrDefaultAsync(ct);
        return primary is { } user ? (await accounts.GetManyAsync([user], ct)).SingleOrDefault()?.Phone : null;
    }
}

internal sealed class RequestStudentIdCodeHandler(StudentAccess access, StudentIdCodes phones, IOneTimeCodeService codes)
    : ICommandHandler<RequestStudentIdCodeCommand, StudentIdCodeSent>
{
    public async Task<Result<StudentIdCodeSent>> HandleAsync(RequestStudentIdCodeCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.StudentId, StudentsPermissions.IdNumberChange, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        if (await phones.PrimaryPhoneAsync(student.Id, ct) is not { } phone)
        {
            return StudentsErrors.NoPrimaryPhone;
        }

        Result sent = await codes.SendAsync(phone, OneTimeCodePurpose.StudentIdChange, ct);
        return sent.IsSuccess ? new StudentIdCodeSent(PhoneNumbers.Mask(phone)) : sent.Error;
    }
}

internal sealed partial class ChangeStudentIdHandler(
    StudentsDbContext db, StudentAccess access, StudentReads reads, StudentIdCodes phones, IOneTimeCodeService codes, TimeProvider clock)
    : ICommandHandler<ChangeStudentIdCommand, StudentDetails>
{
    public async Task<Result<StudentDetails>> HandleAsync(ChangeStudentIdCommand command, CancellationToken ct = default)
    {
        if (await access.FindAsync(command.StudentId, StudentsPermissions.IdNumberChange, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        if (!StudentMapping.TryParse(command.IdType, out StudentIdType type) || !IdPattern().IsMatch(command.IdNumber?.Trim() ?? string.Empty))
        {
            return new ValidationError([new("idNumber", "validation.invalid", "Choose an ID type and enter 1 to 20 letters or digits.")]);
        }

        if (await reads.IdNumberTakenAsync(command.IdNumber!, student.Id, ct))
        {
            return StudentsErrors.IdNumberTaken;
        }

        if (await phones.PrimaryPhoneAsync(student.Id, ct) is not { } phone)
        {
            return StudentsErrors.NoPrimaryPhone;
        }

        if (!await codes.VerifyAsync(phone, OneTimeCodePurpose.StudentIdChange, command.Code ?? string.Empty, ct))
        {
            return StudentsErrors.CodeInvalid;
        }

        student.SetId(type, command.IdNumber!);
        db.Outbox().Enqueue(new StudentIdChanged(Guid.CreateVersion7(), clock.GetUtcNow(), student.Id));
        await db.SaveChangesAsync(ct);
        return await reads.DetailsAsync(student, ct);
    }

    [GeneratedRegex("^[A-Za-z0-9]{1,20}$")]
    private static partial Regex IdPattern();
}
