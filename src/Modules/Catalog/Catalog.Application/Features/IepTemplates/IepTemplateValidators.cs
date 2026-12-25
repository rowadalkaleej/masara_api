using Catalog.Contracts.IepTemplates;
using FluentValidation;

namespace Catalog.Application.Features.IepTemplates;

internal sealed class GetStartingIepTemplateValidator : AbstractValidator<GetStartingIepTemplateQuery>
{
    public GetStartingIepTemplateValidator() =>
        RuleFor(q => q.AgeMonths).GreaterThanOrEqualTo(0).WithErrorCode("validation.out_of_range").WithMessage("An age is 0 months or more.");
}
