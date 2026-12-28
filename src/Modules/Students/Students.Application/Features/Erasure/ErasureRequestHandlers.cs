using System.Net.Mail;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Education.Contracts;
using FluentValidation;
using Identity.Contracts.Parents;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using SharedKernel.People;
using Students.Application.Features.Students;
using Students.Contracts;
using Students.Contracts.Erasure;
using Students.Domain;
using Students.Domain.Erasure;
using Students.Domain.Families;
using Students.Domain.Students;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Erasure;

internal static class ErasureContact
{
    /// <summary>The phone number as E.164, or the e-mail address; null when it is neither.</summary>
    public static string? Read(string? value)
    {
        string text = value?.Trim() ?? string.Empty;
        return !text.Contains('@') ? PhoneNumbers.Normalize(text)
            : text.Length <= ErasureRequest.ContactMaxLength && MailAddress.TryCreate(text, out MailAddress? address) && address.Address == text ? text : null;
    }
}

internal sealed class RecordErasureRequestValidator : AbstractValidator<RecordErasureRequestCommand>
{
    public RecordErasureRequestValidator()
    {
        RuleFor(c => c.Input).NotNull();
        When(c => c.Input is not null, () =>
        {
            RuleFor(c => c.Input.AskedBy).Must(a => StudentMapping.TryParse(a, out ErasureAsker _)).WithErrorCode("validation.invalid").OverridePropertyName("AskedBy");
            RuleFor(c => c.Input.GuardianUserId).NotEmpty().When(c => Asks(c, ErasureAsker.Guardian)).OverridePropertyName("GuardianUserId");
            RuleFor(c => c.Input.Name).NotEmpty().When(c => Asks(c, ErasureAsker.FormerGuardian)).OverridePropertyName("Name");
            RuleFor(c => c.Input.Name).MaximumLength(ErasureRequest.NameMaxLength).OverridePropertyName("Name");
            RuleFor(c => c.Input.Relation).NotEmpty().When(c => Asks(c, ErasureAsker.FormerGuardian)).OverridePropertyName("Relation");
            RuleFor(c => c.Input.Relation).MaximumLength(ErasureRequest.RelationMaxLength).OverridePropertyName("Relation");
            RuleFor(c => c.Input.Contact).Must(t => string.IsNullOrWhiteSpace(t) || ErasureContact.Read(t) is not null).WithErrorCode("validation.invalid")
                .WithMessage("Enter a phone number or an e-mail address.").OverridePropertyName("Contact");
            RuleFor(c => c.Input.GuardianshipProof).MaximumLength(ErasureRequest.TextMaxLength).OverridePropertyName("GuardianshipProof");
        });
    }

    private static bool Asks(RecordErasureRequestCommand command, ErasureAsker asker) => StudentMapping.TryParse(command.Input.AskedBy, out ErasureAsker who) && who == asker;
}

internal sealed class RecordErasureRequestHandler(
    StudentsDbContext db, StudentAccess access, ErasureRequestReads reads, SchoolDayReads days, IEducationDirectory education,
    IParentAccounts accounts, ICurrentUser currentUser, TimeProvider clock) : ICommandHandler<RecordErasureRequestCommand, ErasureRequestItem>
{
    public async Task<Result<ErasureRequestItem>> HandleAsync(RecordErasureRequestCommand command, CancellationToken ct = default)
    {
        // An erasure takes the names from all requests of the student, so none may be saved behind its back.
        await db.LockStudentRowAsync(command.StudentId, ct);
        if (await access.FindAsync(command.StudentId, StudentsPermissions.ErasureRequest, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        if (await db.ErasureRequests.AnyAsync(r => r.StudentId == student.Id && r.Decision == null, ct))
        {
            return StudentsErrors.ErasureRequestOpen;
        }

        ErasureRequestInput input = command.Input;
        ErasureAsker askedBy = StudentMapping.Parse<ErasureAsker>(input.AskedBy);
        (string? name, string? relation) = askedBy == ErasureAsker.FormerGuardian ? (input.Name, input.Relation) : (null, null);
        if (askedBy == ErasureAsker.Guardian)
        {
            if (await db.Guardians.AsNoTracking().SingleOrDefaultAsync(g => g.StudentId == student.Id && g.UserId == input.GuardianUserId, ct) is not { } guardian
                || (await accounts.GetManyAsync([guardian.UserId], ct)).SingleOrDefault() is not { } account)
            {
                return StudentsErrors.GuardianNotFound;
            }

            name = account.FullName;
            relation = guardian.Relation == GuardianRelation.Other ? guardian.RelationOther ?? nameof(GuardianRelation.Other) : guardian.Relation.ToString();
        }

        DateOnly today = await days.TodayAsync(student.BranchId, ct);
        int age = Rarity.AgeOn(student.DateOfBirth, today);
        if (askedBy == ErasureAsker.Student && !ErasureAge.StudentMayAsk(await LastGradeAsync(student.Id, ct), age))
        {
            return StudentsErrors.ErasureStudentTooYoung;
        }

        bool needsProof = askedBy != ErasureAsker.Student && age >= ErasureAge.Adult;
        if (needsProof && string.IsNullOrWhiteSpace(input.GuardianshipProof))
        {
            return StudentsErrors.ErasureProofRequired;
        }

        var request = ErasureRequest.Record(student.Id, askedBy, name, relation, ErasureContact.Read(input.Contact), needsProof ? input.GuardianshipProof : null, today,
            currentUser.UserId, clock.GetUtcNow());
        db.ErasureRequests.Add(request);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (StudentReads.IsUniqueViolation(ex))
        {
            return StudentsErrors.ErasureRequestOpen;
        }

        return await reads.ItemAsync(request.Id, ct);
    }

    private async Task<string?> LastGradeAsync(Guid studentId, CancellationToken ct) =>
        await db.Enrolments.Where(e => e.StudentId == studentId).OrderByDescending(e => e.CreatedAt).Select(e => (Guid?)e.GradeId).FirstOrDefaultAsync(ct) is { } grade
            ? (await education.GetGradesAsync([grade], ct)).SingleOrDefault()?.Code
            : null;
}

/// <summary>What the decisions share. The lock of the student comes first, so of two decisions at the same moment the second one finds the first.</summary>
internal sealed class ErasureDecisionWrites(StudentsDbContext db, TimeProvider clock)
{
    /// <summary>The request, tracked, when it can still be decided and, with <paramref name="tell"/>, the person can be told.</summary>
    public async Task<Result<ErasureRequest>> OpenAsync(Guid requestId, bool tell, CancellationToken ct)
    {
        if (await db.ErasureRequests.Where(r => r.Id == requestId).Select(r => (Guid?)r.StudentId).SingleOrDefaultAsync(ct) is not { } student)
        {
            return StudentsErrors.ErasureRequestNotFound;
        }

        await db.LockStudentRowAsync(student, ct);
        ErasureRequest request = await db.ErasureRequests.SingleAsync(r => r.Id == requestId, ct);
        return request.Decision is not null ? StudentsErrors.ErasureRequestDecided
            : tell && request.Contact is null ? StudentsErrors.ErasureNoContact
            : request;
    }

    /// <summary>Saved with the decision, and sent after the commit. After an erasure, never before it: that clears the outbox.</summary>
    public async Task TellAsync(ErasureMessage message, CancellationToken ct)
    {
        db.ErasureMessages.Add(message);
        db.Outbox().Enqueue(new ErasureMessageReady(Guid.CreateVersion7(), clock.GetUtcNow(), message.Id));
        await db.SaveChangesAsync(ct);
    }
}

internal sealed class ApproveErasureRequestValidator : AbstractValidator<ApproveErasureRequestCommand>
{
    public ApproveErasureRequestValidator()
    {
        RuleFor(c => c.Parts).Must(ErasureWrites.AreParts).WithErrorCode("validation.invalid");
        RuleFor(c => c.Tell).NotNull();
        RuleFor(c => c.Note).MaximumLength(ErasureRequest.TextMaxLength);
    }
}

internal sealed class ApproveErasureRequestHandler(
    StudentsDbContext db, ErasureDecisionWrites decisions, ErasureWrites writes, ErasurePeriodReads periods, ErasureRequestReads reads, ICurrentUser currentUser,
    TimeProvider clock) : ICommandHandler<ApproveErasureRequestCommand, ErasureApproved>
{
    public async Task<Result<ErasureApproved>> HandleAsync(ApproveErasureRequestCommand command, CancellationToken ct = default)
    {
        bool tell = command.Tell!.Value;
        Result<ErasureRequest> open = await decisions.OpenAsync(command.RequestId, tell, ct);
        if (open.IsFailure)
        {
            return open.Error;
        }

        ErasureRequest request = open.Value!;
        if (await db.Students.AsNoTracking().SingleOrDefaultAsync(s => s.Id == request.StudentId, ct) is not { } student)
        {
            return StudentsErrors.StudentNotFound;
        }

        StudentKeeping keeping = await periods.OfAsync(student, ct);
        ErasureParts parts = PartsOf(keeping);
        if (!ErasureWrites.AreConfirmed(parts, command.Parts))
        {
            return StudentsErrors.ErasurePartsChanged;
        }

        string? contact = request.Contact;
        DateTimeOffset now = clock.GetUtcNow();
        request.Approve(command.Note, tell, currentUser.UserId, now);
        await db.SaveChangesAsync(ct);
        Result<ErasedStudent> erased = await writes.EraseAsync(student, keeping, parts, ErasureReason.Request, ct);
        if (erased.IsFailure)
        {
            return erased.Error;
        }

        if (tell)
        {
            await decisions.TellAsync(new ErasureMessage
            {
                RequestId = request.Id,
                Type = ErasureMessageType.Approved,
                Contact = contact!,
                RequestedOn = request.RecordedOn,
                MedicalKept = !keeping.MedicalIsDue,
                MedicalKeptUntil = erased.Value!.MedicalKeptUntil,
                BackupExpiresOn = erased.Value.BackupExpiresOn,
                CreatedAt = now,
            }, ct);
        }

        return new ErasureApproved(await reads.ItemAsync(request.Id, ct), erased.Value!);
    }

    /// <summary>The medical records only when their period has ended: until then the law is taken to set one.</summary>
    public static ErasureParts PartsOf(StudentKeeping keeping) => keeping.MedicalIsDue ? ErasureParts.All : ErasureParts.Rest;
}

internal sealed class RefuseErasureRequestValidator : AbstractValidator<RefuseErasureRequestCommand>
{
    public RefuseErasureRequestValidator()
    {
        RuleFor(c => c.Reason).Must(r => StudentMapping.TryParse(r, out ErasureRefusal _)).WithErrorCode("validation.invalid");
        RuleFor(c => c.Tell).NotNull();
        RuleFor(c => c.Note).MaximumLength(ErasureRequest.TextMaxLength);
    }
}

internal sealed class RefuseErasureRequestHandler(
    StudentsDbContext db, ErasureDecisionWrites decisions, ErasureRequestReads reads, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<RefuseErasureRequestCommand, ErasureRequestItem>
{
    public async Task<Result<ErasureRequestItem>> HandleAsync(RefuseErasureRequestCommand command, CancellationToken ct = default)
    {
        bool tell = command.Tell!.Value;
        Result<ErasureRequest> open = await decisions.OpenAsync(command.RequestId, tell, ct);
        if (open.IsFailure)
        {
            return open.Error;
        }

        ErasureRequest request = open.Value!;
        string? contact = request.Contact;
        ErasureRefusal reason = StudentMapping.Parse<ErasureRefusal>(command.Reason);
        DateTimeOffset now = clock.GetUtcNow();
        request.Refuse(reason, command.Note, tell, currentUser.UserId, now);
        await db.SaveChangesAsync(ct);
        if (tell)
        {
            await decisions.TellAsync(new ErasureMessage
            {
                RequestId = request.Id, Type = ErasureMessageType.Refused, Contact = contact!, RequestedOn = request.RecordedOn, RefusalReason = reason, CreatedAt = now,
            }, ct);
        }

        return await reads.ItemAsync(request.Id, ct);
    }
}

internal sealed class ExtendErasureRequestValidator : AbstractValidator<ExtendErasureRequestCommand>
{
    public ExtendErasureRequestValidator()
    {
        RuleFor(c => c.Days).InclusiveBetween(1, ErasureRequest.MaxExtensionDays);
        RuleFor(c => c.Reason).NotEmpty().MaximumLength(ErasureRequest.ExtensionReasonMaxLength);
        RuleFor(c => c.Tell).NotNull();
    }
}

internal sealed class ExtendErasureRequestHandler(
    StudentsDbContext db, ErasureDecisionWrites decisions, ErasureRequestReads reads, SchoolDayReads days, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<ExtendErasureRequestCommand, ErasureRequestItem>
{
    public async Task<Result<ErasureRequestItem>> HandleAsync(ExtendErasureRequestCommand command, CancellationToken ct = default)
    {
        bool tell = command.Tell!.Value;
        Result<ErasureRequest> open = await decisions.OpenAsync(command.RequestId, tell, ct);
        if (open.IsFailure)
        {
            return open.Error;
        }

        ErasureRequest request = open.Value!;
        if (request.ExtendedAt is not null)
        {
            return StudentsErrors.ErasureAlreadyExtended;
        }

        Guid? branch = await db.Students.Where(s => s.Id == request.StudentId).Select(s => (Guid?)s.BranchId).SingleOrDefaultAsync(ct);
        if (!request.CanBeExtendedOn(await days.TodayAsync(branch, ct)))
        {
            return StudentsErrors.ErasureExtensionTooLate;
        }

        DateTimeOffset now = clock.GetUtcNow();
        request.Extend(command.Days, command.Reason!, tell, currentUser.UserId, now);
        await db.SaveChangesAsync(ct);
        if (tell)
        {
            await decisions.TellAsync(new ErasureMessage
            {
                RequestId = request.Id, Type = ErasureMessageType.Extended, Contact = request.Contact!, RequestedOn = request.RecordedOn, DueOn = request.DueOn,
                ExtensionReason = request.ExtensionReason, CreatedAt = now,
            }, ct);
        }

        return await reads.ItemAsync(request.Id, ct);
    }
}
