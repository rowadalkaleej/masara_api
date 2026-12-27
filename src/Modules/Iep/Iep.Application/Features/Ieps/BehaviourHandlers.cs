using BuildingBlocks.Messaging;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

internal abstract class BehaviourValidator<T> : AbstractValidator<T>
    where T : IBehaviourValues
{
    protected BehaviourValidator()
    {
        RuleFor(c => c.Behaviour).NotEmpty().MaximumLength(IepBehaviour.TextMaxLength);
        RuleFor(c => c.LikelyReason).IsNameOf<T, LikelyReason>();
        RuleFor(c => c.StrategyIds).NotEmpty();
        RuleFor(c => c.ResponsibleId).NotNull();
        RuleFor(c => c.ReplacementBehaviour).NotEmpty().MaximumLength(IepBehaviour.TextMaxLength);
        RuleFor(c => c.WhatToDo).NotEmpty().MaximumLength(IepBehaviour.TextMaxLength);
    }
}

/// <summary>What an entry of the behaviour plan becomes.</summary>
internal sealed class BehaviourReads(TeachingStrategyReads strategies, CareTeamReads careTeams)
{
    /// <summary>The strategies, the responsible person and the objective are checked when they are chosen: what the entry has stays.</summary>
    /// <param name="current">Null for a new entry.</param>
    public async Task<Result<BehaviourTerms>> TermsAsync(IepToChange edit, IBehaviourValues values, IepBehaviour? current, CancellationToken ct)
    {
        Guid[] asked = [.. values.StrategyIds!.Distinct()];
        IReadOnlyList<PickedEntry> picked = await strategies.PickAsync(asked, [.. current?.Strategies.Select(s => s.Strategy) ?? []], ct);
        if (picked.Count != asked.Length)
        {
            return IepErrors.BehaviourStrategyNotOffered;
        }

        Guid responsible = values.ResponsibleId!.Value;
        if (responsible != current?.ResponsibleId && !(await careTeams.WithAccessAsync(edit.Rights.Student!, ct)).Contains(responsible))
        {
            return IepErrors.BehaviourResponsibleNotOnCareTeam;
        }

        Result<IepObjective?> objective = ObjectiveOf(edit.Iep, values.ObjectiveId, current);
        return objective.IsFailure
            ? objective.Error
            : new BehaviourTerms(
                values.Behaviour!.Trim(), Enum.Parse<LikelyReason>(values.LikelyReason!), picked, responsible, values.ReplacementBehaviour!.Trim(),
                values.WhatToDo!.Trim(), objective.Value);
    }

    private static Result<IepObjective?> ObjectiveOf(IndividualPlan iep, Guid? id, IepBehaviour? current) =>
        id is null ? Result.Success<IepObjective?>(null)
            : iep.Objectives.SingleOrDefault(o => o.Id == id) is not { } objective ? IepErrors.ObjectiveNotFound
            : id == current?.ObjectiveId ? objective
            : objective.MeasurementType != MeasurementType.Quantity ? IepErrors.BehaviourObjectiveNotQuantity
            : objective.IsReadOnly ? IepErrors.ObjectiveReadOnly
            : objective;
}

internal sealed class AddIepBehaviourValidator : BehaviourValidator<AddIepBehaviourCommand>;

internal sealed class AddIepBehaviourHandler(IepEditWrites edits, BehaviourReads behaviours, IepReads ieps) : ICommandHandler<AddIepBehaviourCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(AddIepBehaviourCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        Result<BehaviourTerms> terms = found.IsFailure ? found.Error : await behaviours.TermsAsync(found.Value!, command, null, ct);
        if (terms.IsFailure)
        {
            return terms.Error;
        }

        IepValue responsible = await ieps.NameAsync(terms.Value!.ResponsibleId, ct);
        return await edits.SaveAsync(found.Value!, IepHistoryKind.BehaviourAdded, (i, now) => i.AddBehaviour(terms.Value, responsible, now), ct);
    }
}

internal sealed class ChangeIepBehaviourValidator : BehaviourValidator<ChangeIepBehaviourCommand>;

internal sealed class ChangeIepBehaviourHandler(IepEditWrites edits, BehaviourReads behaviours, IepReads ieps)
    : ICommandHandler<ChangeIepBehaviourCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ChangeIepBehaviourCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (found.Value!.Iep.Behaviours.SingleOrDefault(b => b.Id == command.BehaviourId) is not { } behaviour)
        {
            return IepErrors.BehaviourNotFound;
        }

        Result<BehaviourTerms> terms = await behaviours.TermsAsync(found.Value, command, behaviour, ct);
        if (terms.IsFailure)
        {
            return terms.Error;
        }

        IReadOnlyDictionary<Guid, IepValue> names = await ieps.NamesAsync([behaviour.ResponsibleId, terms.Value!.ResponsibleId], ct);
        return await edits.SaveAsync(
            found.Value, IepHistoryKind.BehaviourChanged,
            (i, now) => i.ChangeBehaviour(behaviour, terms.Value, names[behaviour.ResponsibleId], names[terms.Value.ResponsibleId], now), ct);
    }
}

internal sealed class RemoveIepBehaviourHandler(IepEditWrites edits, IepReads ieps) : ICommandHandler<RemoveIepBehaviourCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(RemoveIepBehaviourCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (found.Value!.Iep.Behaviours.SingleOrDefault(b => b.Id == command.BehaviourId) is not { } behaviour)
        {
            return IepErrors.BehaviourNotFound;
        }

        IepValue responsible = await ieps.NameAsync(behaviour.ResponsibleId, ct);
        return await edits.SaveAsync(found.Value, IepHistoryKind.BehaviourRemoved, (i, now) => i.RemoveBehaviour(behaviour, responsible, now), ct);
    }
}
