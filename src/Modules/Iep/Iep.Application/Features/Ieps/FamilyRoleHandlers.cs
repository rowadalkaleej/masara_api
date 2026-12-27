using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Iep.Contracts;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal sealed class ChangeFamilyRoleValidator : AbstractValidator<ChangeFamilyRoleCommand>
{
    public ChangeFamilyRoleValidator()
    {
        RuleFor(c => c.ContactHow).MaximumLength(FamilyContact.ContactMaxLength);
        RuleFor(c => c.ContactHowOften).MaximumLength(FamilyContact.ContactMaxLength);
        RuleFor(c => c.Guidance).MaximumLength(Written.NoteMaxLength);
    }
}

internal sealed class ChangeFamilyRoleHandler(IepEditWrites edits) : ICommandHandler<ChangeFamilyRoleCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ChangeFamilyRoleCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        FamilyContact next = new(Written.OrNull(command.ContactHow), Written.OrNull(command.ContactHowOften), Written.OrNull(command.Guidance));
        return found.IsFailure
            ? found.Error
            : await edits.SaveAsync(found.Value!, IepHistoryKind.FamilyRoleChanged, (i, now) => i.ChangeFamilyContact(next, now), ct);
    }
}

internal sealed class InstructionValidator : AbstractValidator<IepText>
{
    /// <summary>The limit is that of the family activity in the catalog, which fills it in.</summary>
    public InstructionValidator()
    {
        RuleFor(t => t.Ar).MaximumLength(Written.NoteMaxLength);
        RuleFor(t => t.En).MaximumLength(Written.NoteMaxLength);
    }

    public static bool IsWritten(IepText? text) => text is null || Written.OrNull(text) is not { Ar: null, En: null };
}

internal sealed class AddFamilyPracticeValidator : AbstractValidator<AddFamilyPracticeCommand>
{
    public AddFamilyPracticeValidator()
    {
        RuleFor(c => c.ObjectiveId).NotNull();
        RuleFor(c => c.Instruction).NotNull().Must(InstructionValidator.IsWritten).WithErrorCode(ValidationErrorCodes.Required);
        RuleFor(c => c.Instruction!).SetValidator(new InstructionValidator()).When(c => c.Instruction is not null);
    }
}

internal sealed class AddFamilyPracticeHandler(IepEditWrites edits) : ICommandHandler<AddFamilyPracticeCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(AddFamilyPracticeCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        IndividualPlan iep = found.Value!.Iep;
        return iep.Objectives.SingleOrDefault(o => o.Id == command.ObjectiveId) is not { } objective ? IepErrors.ObjectiveNotFound
            : iep.FamilyPractices.Any(p => p.ObjectiveId == objective.Id) ? IepErrors.FamilyPracticeAlreadyAdded
            : objective.IsPending ? IepErrors.FamilyPracticePending
            : objective.IsReadOnly ? IepErrors.ObjectiveReadOnly
            : await edits.SaveAsync(
                found.Value, IepHistoryKind.FamilyPracticeAdded, (i, now) => i.AddFamilyPractice(objective, Written.OrNull(command.Instruction!), now), ct);
    }
}

internal sealed class ChangeFamilyPracticeValidator : AbstractValidator<ChangeFamilyPracticeCommand>
{
    public ChangeFamilyPracticeValidator()
    {
        RuleFor(c => c.Instruction).NotNull().Must(InstructionValidator.IsWritten).WithErrorCode(ValidationErrorCodes.Required);
        RuleFor(c => c.Instruction!).SetValidator(new InstructionValidator()).When(c => c.Instruction is not null);
    }
}

internal sealed class ChangeFamilyPracticeHandler(IepEditWrites edits) : ICommandHandler<ChangeFamilyPracticeCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ChangeFamilyPracticeCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        return found.IsFailure ? found.Error
            : found.Value!.Iep.FamilyPractices.SingleOrDefault(p => p.Id == command.PracticeId) is { } practice
                ? await edits.SaveAsync(
                    found.Value, IepHistoryKind.FamilyPracticeChanged,
                    (i, now) => i.ChangeFamilyPractice(practice, Written.OrNull(command.Instruction!), now), ct)
                : IepErrors.FamilyPracticeNotFound;
    }
}

internal sealed class RemoveFamilyPracticeHandler(IepEditWrites edits) : ICommandHandler<RemoveFamilyPracticeCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(RemoveFamilyPracticeCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        return found.IsFailure ? found.Error
            : found.Value!.Iep.FamilyPractices.SingleOrDefault(p => p.Id == command.PracticeId) is { } practice
                ? await edits.SaveAsync(found.Value, IepHistoryKind.FamilyPracticeRemoved, (i, now) => i.RemoveFamilyPractice(practice, now), ct)
                : IepErrors.FamilyPracticeNotFound;
    }
}

internal sealed class OpenDoneMarkPhotoHandler(IepAccess access, IFamilyDoneMarks doneMarks) : IQueryHandler<OpenDoneMarkPhotoQuery, IepFileContent>
{
    public async Task<Result<IepFileContent>> HandleAsync(OpenDoneMarkPhotoQuery query, CancellationToken ct = default)
    {
        StudentIepRights rights = await access.ToIepAsync(query.Id, ct);
        return rights.Right == IepRight.None ? IepErrors.IepNotFound
            : rights.MayReadDoneMarks && await doneMarks.OpenPhotoAsync(query.Id, query.DoneMarkId, ct) is { } photo
                ? new IepFileContent(photo.Content, photo.ContentType, photo.FileName)
                : IepErrors.DoneMarkPhotoNotFound;
    }
}
