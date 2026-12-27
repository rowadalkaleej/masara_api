using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal static class SectionNames
{
    public static IRuleBuilderOptions<T, string?> IsSection<T>(this IRuleBuilder<T, string?> rule) => rule.IsNameOf<T, IepSection>();

    /// <summary>One of the names, which a number is not.</summary>
    public static IRuleBuilderOptions<T, string?> IsNameOf<T, TEnum>(this IRuleBuilder<T, string?> rule)
        where TEnum : struct, Enum =>
        rule.NotEmpty().Must(n => n is null || Enum.GetNames<TEnum>().Contains(n)).WithErrorCode(ValidationErrorCodes.Invalid);
}

internal sealed class AddIepSectionValidator : AbstractValidator<AddIepSectionCommand>
{
    public AddIepSectionValidator() => RuleFor(c => c.Section).IsSection();
}

internal sealed class AddIepSectionHandler(IepEditWrites edits) : ICommandHandler<AddIepSectionCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(AddIepSectionCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        return found.IsFailure
            ? found.Error
            : await edits.SaveAsync(
                found.Value!, IepHistoryKind.SectionAdded, (i, now) => i.AddSection(Enum.Parse<IepSection>(command.Section!), now), ct);
    }
}

internal sealed class RemoveIepSectionValidator : AbstractValidator<RemoveIepSectionCommand>
{
    public RemoveIepSectionValidator() => RuleFor(c => c.Section).IsSection();
}

internal sealed class RemoveIepSectionHandler(IepEditWrites edits) : ICommandHandler<RemoveIepSectionCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(RemoveIepSectionCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        IepSection section = Enum.Parse<IepSection>(command.Section!);
        return RefusalOf(found.Value!.Iep, section) is { } refusal
            ? refusal
            : await edits.SaveAsync(found.Value, IepHistoryKind.SectionRemoved, (i, now) => i.RemoveSection(section, now), ct);
    }

    /// <summary>Why the section cannot be hidden again; null when it can.</summary>
    public static Error? RefusalOf(IndividualPlan iep, IepSection section) =>
        iep.IsWritten(section) ? IepErrors.SectionNotEmpty
            : iep.StateOf(section) != IndividualPlan.Hidden ? IepErrors.SectionInSettings
            : !iep.IsAdded(section) ? IepErrors.SectionNotAdded
            : null;
}
