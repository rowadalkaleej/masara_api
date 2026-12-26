using BuildingBlocks.Validation;
using Diagnosis.Application.Features.MedicalDiagnoses;
using Diagnosis.Contracts.Sections;
using Diagnosis.Domain.Sections;
using FluentValidation;

namespace Diagnosis.Application.Features.Sections;

internal static class DecisionInputs
{
    /// <summary>What <see cref="DecisionInputValidator"/> let through.</summary>
    public static DecidedItem[] ToDecided(this IEnumerable<DecisionInput> inputs) =>
        [.. inputs.Select(d => new DecidedItem(d.ItemId!.Value, Enum.Parse<DecisionKind>(d.Decision!), (int?)d.Priority, d.Note, d.IsNoteInternal!.Value))];
}

/// <summary>For a proposal and for a confirmed decision.</summary>
internal sealed class DecisionInputValidator : AbstractValidator<DecisionInput>
{
    public DecisionInputValidator()
    {
        RuleFor(d => d.ItemId).NotEmpty();
        RuleFor(d => d.Decision).NotNull().Must(EnumNames.Has<DecisionKind>).WithErrorCode(ValidationErrorCodes.Invalid);
        RuleFor(d => d.Priority).Must(IsPriority).WithErrorCode(ValidationErrorCodes.Range)
            .WithMessage($"A priority is a whole number from {ItemProposal.LowestPriority} to {ItemProposal.HighestPriority}.");
        RuleFor(d => d.Note).MaximumLength(DiagnosisSection.NoteMaxLength);
        RuleFor(d => d.IsNoteInternal).NotNull();
    }

    /// <summary>One that fits, or none.</summary>
    private static bool IsPriority(decimal? sent) =>
        sent is not { } priority
            || priority is >= ItemProposal.LowestPriority and <= ItemProposal.HighestPriority && decimal.Truncate(priority) == priority;
}
