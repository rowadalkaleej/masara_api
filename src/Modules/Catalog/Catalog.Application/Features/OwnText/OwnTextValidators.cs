using Catalog.Contracts.OwnText;
using Catalog.Domain.OwnText;
using FluentValidation;

namespace Catalog.Application.Features.OwnText;

/// <summary>What the decision alone says. The wording and the goal are checked by the objective made from them.</summary>
internal sealed class DecideOwnTextValidator : AbstractValidator<DecideOwnTextCommand>
{
    public DecideOwnTextValidator()
    {
        RuleFor(c => c.Input.Decision).Must(d => OwnTexts.DecisionOf(d) is not null).OverridePropertyName("Decision")
            .WithErrorCode("validation.invalid").WithMessage($"One of: {string.Join(", ", Enum.GetNames<OwnTextDecision>())}.");
        RuleFor(c => c.Input.GoalId).Null().When(c => OwnTexts.DecisionOf(c.Input.Decision) == OwnTextDecision.KeepOnIepOnly).OverridePropertyName("GoalId")
            .WithErrorCode("validation.not_allowed").WithMessage("Nothing is added to the catalog, so there is no goal to choose.");
        RuleFor(c => c.Input.Wording).Null()
            .When(c => OwnTexts.DecisionOf(c.Input.Decision) is OwnTextDecision.AddAsIs or OwnTextDecision.KeepOnIepOnly).OverridePropertyName("Wording")
            .WithErrorCode("validation.not_allowed").WithMessage("Only an edited text has another wording.");
    }
}
