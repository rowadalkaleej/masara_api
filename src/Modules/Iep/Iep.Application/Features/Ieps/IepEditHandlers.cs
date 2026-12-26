using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using Catalog.Contracts;
using FluentValidation;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>The limits are those of an IEP template in the catalog.</summary>
internal sealed class ChangeIepSettingsValidator : AbstractValidator<ChangeIepSettingsCommand>
{
    public ChangeIepSettingsValidator()
    {
        RuleFor(c => c.Settings).NotNull();
        RuleFor(c => c.Settings!).SetValidator(new SettingsValidator()).When(c => c.Settings is not null);
    }

    private sealed class SettingsValidator : AbstractValidator<IepSettingsValues>
    {
        private const int MaxDays = 365;
        private const int MaxMonths = 60;
        private const int MaxSessions = 100;

        public SettingsValidator()
        {
            RuleFor(s => s.Length).NotNull().Must(l => l is null || CatalogDefinitions.IepLengths.Contains(l)).WithErrorCode(ValidationErrorCodes.Invalid);
            RuleFor(s => s.LengthMonths).NotNull().InclusiveBetween(1, MaxMonths).When(s => s.Length == CatalogDefinitions.LengthInMonths);
            RuleFor(s => s.LengthMonths).Null().When(s => s.Length != CatalogDefinitions.LengthInMonths);
            RuleFor(s => s.NoticeDays).NotNull().InclusiveBetween(0, MaxDays);
            RuleFor(s => s.GraceDays).NotNull().InclusiveBetween(0, MaxDays);
            RuleFor(s => s.BehaviourPlan).NotNull().Must(IsSectionState).WithErrorCode(ValidationErrorCodes.Invalid);
            RuleFor(s => s.TransitionPlan).NotNull().Must(IsSectionState).WithErrorCode(ValidationErrorCodes.Invalid);
            RuleFor(s => s.FamilyRole).NotNull().Must(IsSectionState).WithErrorCode(ValidationErrorCodes.Invalid);
            RuleFor(s => s.Consultation).NotNull().Must(IsSectionState).WithErrorCode(ValidationErrorCodes.Invalid);
            RuleFor(s => s.SessionsWithoutImprovement).InclusiveBetween(1, MaxSessions);
            RuleFor(s => s.DaysWithoutSession).InclusiveBetween(1, MaxDays);
            RuleFor(s => s.FollowUpCheckDays).InclusiveBetween(1, MaxDays);
            RuleFor(s => s.MasteryRule).NotNull();
            RuleFor(s => s.MasteryRule!.Sessions).InclusiveBetween(1, MaxSessions).When(s => s.MasteryRule is not null);
            RuleFor(s => s.GuardianSees).NotNull().Must(parts => parts is null || parts.All(p => CatalogDefinitions.GuardianParts.Contains(p)))
                .WithErrorCode(ValidationErrorCodes.Invalid);
        }

        private static bool IsSectionState(string? state) => state is null || CatalogDefinitions.SectionStates.Contains(state);
    }
}

internal sealed class ChangeIepSettingsHandler(IepEditWrites edits) : ICommandHandler<ChangeIepSettingsCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ChangeIepSettingsCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        IepSettingsValues s = command.Settings!;
        IepSettings next = new(
            s.Length!, s.LengthMonths, s.NoticeDays!.Value, s.GraceDays!.Value, s.BehaviourPlan!, s.TransitionPlan!, s.FamilyRole!, s.Consultation!,
            s.SessionsWithoutImprovement, s.DaysWithoutSession, s.FollowUpCheckDays, s.MasteryRule!.Sessions, s.MasteryRule.Consecutive,
            [.. CatalogDefinitions.GuardianParts.Where(p => s.GuardianSees!.Contains(p))]);
        return await edits.SaveAsync(found.Value!, IepHistoryKind.SettingsChanged, (i, now) => i.ChangeSettings(next, now), ct);
    }
}

internal sealed class ChangePresentLevelValidator : AbstractValidator<ChangePresentLevelCommand>
{
    /// <summary>More than two whole sections of a diagnosis, and the names of their items, fill in.</summary>
    private const int MaxLength = 20_000;

    public ChangePresentLevelValidator()
    {
        RuleFor(c => c.Strengths).NotNull();
        RuleFor(c => c.Strengths!.Ar).MaximumLength(MaxLength).When(c => c.Strengths is not null);
        RuleFor(c => c.Strengths!.En).MaximumLength(MaxLength).When(c => c.Strengths is not null);
        RuleFor(c => c.Needs).NotNull();
        RuleFor(c => c.Needs!.Ar).MaximumLength(MaxLength).When(c => c.Needs is not null);
        RuleFor(c => c.Needs!.En).MaximumLength(MaxLength).When(c => c.Needs is not null);
    }
}

internal sealed class ChangePresentLevelHandler(IepEditWrites edits) : ICommandHandler<ChangePresentLevelCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ChangePresentLevelCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        return found.Value!.Iep.PresentLevels.SingleOrDefault(l => l.Id == command.PresentLevelId) is { } level
            ? await edits.SaveAsync(
                found.Value, IepHistoryKind.PresentLevelChanged,
                (i, now) => i.ChangePresentLevel(level, Text(command.Strengths!), Text(command.Needs!), now), ct)
            : IepErrors.PresentLevelNotFound;
    }

    private static BilingualText Text(IepText text) => new(Written.OrNull(text.Ar), Written.OrNull(text.En));
}

internal sealed class ChangeFamilyPrioritiesValidator : AbstractValidator<ChangeFamilyPrioritiesCommand>
{
    public ChangeFamilyPrioritiesValidator() => RuleFor(c => c.Text).MaximumLength(Written.NoteMaxLength);
}

internal sealed class ChangeFamilyPrioritiesHandler(IepEditWrites edits) : ICommandHandler<ChangeFamilyPrioritiesCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ChangeFamilyPrioritiesCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        return found.IsFailure
            ? found.Error
            : await edits.SaveAsync(
                found.Value!, IepHistoryKind.FamilyPrioritiesChanged, (i, now) => i.ChangeFamilyPriorities(Written.OrNull(command.Text), now), ct);
    }
}

internal sealed class ChangeStudentViewsValidator : AbstractValidator<ChangeStudentViewsCommand>
{
    public ChangeStudentViewsValidator() => RuleFor(c => c.Text).MaximumLength(Written.NoteMaxLength);
}

internal sealed class ChangeStudentViewsHandler(IepEditWrites edits) : ICommandHandler<ChangeStudentViewsCommand, IepItem>
{
    public async Task<Result<IepItem>> HandleAsync(ChangeStudentViewsCommand command, CancellationToken ct = default)
    {
        Result<IepToChange> found = await edits.FindAsync(command.Id, command.ExpectedVersion, ct);
        return found.IsFailure
            ? found.Error
            : await edits.SaveAsync(found.Value!, IepHistoryKind.StudentViewsChanged, (i, now) => i.ChangeStudentViews(Written.OrNull(command.Text), now), ct);
    }
}

/// <summary>A text as a person wrote it.</summary>
internal static class Written
{
    public const int NoteMaxLength = 2000;

    public static string? OrNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
