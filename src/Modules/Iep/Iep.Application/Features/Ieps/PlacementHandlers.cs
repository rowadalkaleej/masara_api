using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal sealed class ChooseIepPlacementValidator : AbstractValidator<ChooseIepPlacementCommand>
{
    public ChooseIepPlacementValidator()
    {
        RuleFor(c => c.Kind).IsNameOf<ChooseIepPlacementCommand, PlacementKind>();
        RuleFor(c => c.PeriodsPerWeek).InclusiveBetween(1, IepPlacement.MaxPeriodsPerWeek);
        RuleFor(c => c.SharedActivities).MaximumLength(Written.NoteMaxLength);
        When(c => c.Kind != nameof(PlacementKind.PartialInclusion), () =>
        {
            RuleFor(c => c.PeriodsPerWeek).Null();
            RuleFor(c => c.SharedActivities).Must(a => Written.OrNull(a) is null).WithErrorCode(ValidationErrorCodes.Invalid);
        });
    }
}

internal sealed class ChooseIepPlacementHandler(IepEditWrites edits) : ICommandHandler<ChooseIepPlacementCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ChooseIepPlacementCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        IepPlacement chosen = new(Enum.Parse<PlacementKind>(command.Kind!), command.PeriodsPerWeek, Written.OrNull(command.SharedActivities));
        return await edits.SaveAsync(found.Value!, IepHistoryKind.PlacementChosen, (i, now) => i.ChoosePlacement(chosen, now), ct);
    }
}
