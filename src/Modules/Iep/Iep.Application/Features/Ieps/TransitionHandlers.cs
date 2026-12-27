using BuildingBlocks.Messaging;
using FluentValidation;
using Identity.Contracts.Users;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal sealed class ChangeTransitionPlanValidator : AbstractValidator<ChangeTransitionPlanCommand>
{
    public ChangeTransitionPlanValidator()
    {
        RuleFor(c => c.Type).IsNameOf<ChangeTransitionPlanCommand, TransitionType>();
        RuleFor(c => c.ExpectedDate).NotNull();
    }
}

internal sealed class ChangeTransitionPlanHandler(IepEditWrites edits) : ICommandHandler<ChangeTransitionPlanCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ChangeTransitionPlanCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        return found.IsFailure
            ? found.Error
            : await edits.SaveAsync(
                found.Value!, IepHistoryKind.TransitionPlanChanged,
                (i, now) => i.ChangeTransition(Enum.Parse<TransitionType>(command.Type!), command.ExpectedDate!.Value, now), ct);
    }
}

internal sealed class RemoveTransitionPlanHandler(IepEditWrites edits, IepReads ieps) : ICommandHandler<RemoveTransitionPlanCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(RemoveTransitionPlanCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (found.Value!.Iep.Transition is not { } transition)
        {
            return IepErrors.TransitionNotFound;
        }

        IReadOnlyDictionary<Guid, IepValue> names = await ieps.NamesAsync(transition.Actions.Select(a => a.ResponsibleId), ct);
        return await edits.SaveAsync(found.Value, IepHistoryKind.TransitionPlanRemoved, (i, now) => i.RemoveTransition(names, now), ct);
    }
}

internal abstract class TransitionActionValidator<T> : AbstractValidator<T>
    where T : ITransitionActionValues
{
    protected TransitionActionValidator()
    {
        RuleFor(c => c.Description).NotEmpty().MaximumLength(IepTransitionAction.DescriptionMaxLength);
        RuleFor(c => c.ResponsibleId).NotNull();
        RuleFor(c => c.DueDate).NotNull();
    }
}

/// <summary>What the edits of the actions share.</summary>
internal sealed class TransitionActionWrites(IepEditWrites edits, IUserDirectory users)
{
    public async Task<Result<PartToChange<IepTransitionAction>>> FindAsync(Guid iepId, Guid id, uint? expectedVersion, CancellationToken ct)
    {
        Result<IepToChange> found = await edits.FindAsync(iepId, expectedVersion, ct);
        return found.IsFailure ? found.Error
            : found.Value!.Iep.Transition?.Actions.SingleOrDefault(a => a.Id == id) is { } action
                ? new PartToChange<IepTransitionAction>(found.Value, action)
                : IepErrors.TransitionActionNotFound;
    }

    /// <summary>The responsible person is checked when they are chosen, and may leave the branch later.</summary>
    /// <param name="current">Null for a new action.</param>
    public async Task<Result<TransitionActionTerms>> TermsAsync(
        IepToChange edit, ITransitionActionValues values, IepTransitionAction? current, CancellationToken ct)
    {
        Guid responsible = values.ResponsibleId!.Value;
        return responsible == current?.ResponsibleId
            || (await users.FilterStaffOfBranchAsync(edit.Rights.Student!.BranchId, [responsible], ct)).Contains(responsible)
            ? new TransitionActionTerms(values.Description!.Trim(), responsible, values.DueDate!.Value)
            : IepErrors.TransitionResponsibleNotStaff;
    }
}

internal sealed class AddTransitionActionValidator : TransitionActionValidator<AddTransitionActionCommand>;

internal sealed class AddTransitionActionHandler(IepEditWrites edits, TransitionActionWrites actions, IepReads ieps)
    : ICommandHandler<AddTransitionActionCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(AddTransitionActionCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (found.Value!.Iep.Transition is null)
        {
            return IepErrors.TransitionNotFound;
        }

        Result<TransitionActionTerms> terms = await actions.TermsAsync(found.Value, command, null, ct);
        if (terms.IsFailure)
        {
            return terms.Error;
        }

        IepValue responsible = await ieps.NameAsync(terms.Value!.ResponsibleId, ct);
        return await edits.SaveAsync(
            found.Value, IepHistoryKind.TransitionActionAdded, (i, now) => i.AddTransitionAction(terms.Value, responsible, now), ct);
    }
}

internal sealed class ChangeTransitionActionValidator : TransitionActionValidator<ChangeTransitionActionCommand>;

internal sealed class ChangeTransitionActionHandler(IepEditWrites edits, TransitionActionWrites actions, IepReads ieps)
    : ICommandHandler<ChangeTransitionActionCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ChangeTransitionActionCommand command, CancellationToken ct = default)
    {
        Result<PartToChange<IepTransitionAction>> found = await actions.FindAsync(command.Id, command.ActionId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange edit, IepTransitionAction action) = found.Value!;
        Result<TransitionActionTerms> terms = await actions.TermsAsync(edit, command, action, ct);
        if (terms.IsFailure)
        {
            return terms.Error;
        }

        IReadOnlyDictionary<Guid, IepValue> names = await ieps.NamesAsync([action.ResponsibleId, terms.Value!.ResponsibleId], ct);
        return await edits.SaveAsync(
            edit, IepHistoryKind.TransitionActionChanged,
            (i, now) => i.ChangeTransitionAction(action, terms.Value, names[action.ResponsibleId], names[terms.Value.ResponsibleId], now), ct);
    }
}

internal sealed class TickTransitionActionValidator : AbstractValidator<TickTransitionActionCommand>
{
    public TickTransitionActionValidator() => RuleFor(c => c.IsDone).NotNull();
}

internal sealed class TickTransitionActionHandler(IepEditWrites edits, TransitionActionWrites actions) : ICommandHandler<TickTransitionActionCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(TickTransitionActionCommand command, CancellationToken ct = default)
    {
        Result<PartToChange<IepTransitionAction>> found = await actions.FindAsync(command.Id, command.ActionId, command.ExpectedVersion, ct);
        return found.IsFailure
            ? found.Error
            : await edits.SaveAsync(
                found.Value!.Edit, IepHistoryKind.TransitionActionChanged,
                (i, now) => i.TickTransitionAction(found.Value.Part, command.IsDone!.Value, edits.UserId, now), ct);
    }
}

internal sealed class RemoveTransitionActionHandler(IepEditWrites edits, TransitionActionWrites actions, IepReads ieps)
    : ICommandHandler<RemoveTransitionActionCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(RemoveTransitionActionCommand command, CancellationToken ct = default)
    {
        Result<PartToChange<IepTransitionAction>> found = await actions.FindAsync(command.Id, command.ActionId, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (IepToChange edit, IepTransitionAction action) = found.Value!;
        IepValue responsible = await ieps.NameAsync(action.ResponsibleId, ct);
        return await edits.SaveAsync(edit, IepHistoryKind.TransitionActionRemoved, (i, now) => i.RemoveTransitionAction(action, responsible, now), ct);
    }
}
