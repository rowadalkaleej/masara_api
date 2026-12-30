using BuildingBlocks.Validation;
using FluentValidation;
using Students.Application.Features.Students;
using Students.Contracts.Families;
using Students.Domain.Families;

namespace Students.Application.Features.Families;

internal sealed class GuardianLinkInputValidator : AbstractValidator<GuardianLinkInput>
{
    public GuardianLinkInputValidator()
    {
        RuleFor(l => l.Relation).Must(r => StudentMapping.TryParse(r, out GuardianRelation _)).WithErrorCode("validation.invalid");
        RuleFor(l => l.RelationOther).NotEmpty().MaximumLength(StudentGuardian.RelationOtherMaxLength)
            .When(l => string.Equals(l.Relation, nameof(GuardianRelation.Other), StringComparison.OrdinalIgnoreCase));
        RuleFor(l => l.KinshipDegree).InclusiveBetween(1, 9).When(l => l.KinshipDegree is not null);
        RuleFor(l => l.Priority).InclusiveBetween(1, 20).When(l => l.Priority is not null);
    }
}

internal sealed class AddGuardianValidator : AbstractValidator<AddGuardianCommand>
{
    public AddGuardianValidator()
    {
        RuleFor(c => c.Link).NotNull().SetValidator(new GuardianLinkInputValidator());
        RuleFor(c => c.Parent!.Email).NotEmpty().When(c => c.UserId is null && c.Parent is not null);
        RuleFor(c => c.Parent!.Phone).NotEmpty().When(c => c.UserId is null && c.Parent is not null);
        RuleFor(c => c.Parent!.Person).NotNull().When(c => c.UserId is null && c.Parent is not null);
        RuleFor(c => c.Parent!.Person!.FirstNameAr).NotEmpty().When(c => c.UserId is null && c.Parent?.Person is not null);
        RuleFor(c => c.Parent!.Person!.FamilyNameAr).NotEmpty().When(c => c.UserId is null && c.Parent?.Person is not null);
    }
}

/// <summary>A guardian given at registration: the same rules as adding one.</summary>
internal sealed class NewGuardianInputValidator : AbstractValidator<NewGuardianInput>
{
    public NewGuardianInputValidator()
    {
        RuleFor(g => g.Link).SetValidator(new GuardianLinkInputValidator()!).When(g => g.Link is not null);
        RuleFor(g => g.Parent).NotNull().When(g => g.UserId is null).WithErrorCode("students.guardians.parent_required");
        RuleFor(g => g.Parent!.Email).NotEmpty().When(g => g.UserId is null && g.Parent is not null);
        RuleFor(g => g.Parent!.Phone).NotEmpty().When(g => g.UserId is null && g.Parent is not null);
        RuleFor(g => g.Parent!.Person).NotNull().When(g => g.UserId is null && g.Parent is not null);
        RuleFor(g => g.Parent!.Person!.FirstNameAr).NotEmpty().When(g => g.UserId is null && g.Parent?.Person is not null);
        RuleFor(g => g.Parent!.Person!.FamilyNameAr).NotEmpty().When(g => g.UserId is null && g.Parent?.Person is not null);
    }
}

internal sealed class UpdateGuardianValidator : AbstractValidator<UpdateGuardianCommand>
{
    public UpdateGuardianValidator() => RuleFor(c => c.Link).NotNull().SetValidator(new GuardianLinkInputValidator());
}

internal sealed class UpdateFamilyValidator : AbstractValidator<UpdateFamilyCommand>
{
    public UpdateFamilyValidator()
    {
        RuleFor(c => c.Input).NotNull();
        RuleFor(c => c.Input.FamilyCardNumber).MaximumLength(Family.CardNumberMaxLength).When(c => c.Input is not null);
        RuleForEach(c => new[] { c.Input.MembersCount, c.Input.SonsCount, c.Input.DaughtersCount }).InclusiveBetween(0, 50).When(c => c.Input is not null)
            .OverridePropertyName("Counts");
        RuleForEach(c => new[] { c.Input.HousingType, c.Input.IncomeLevel, c.Input.ParentsRelationText }).MaximumLength(Family.TextMaxLength)
            .When(c => c.Input is not null).OverridePropertyName("Text");
        RuleFor(c => c.Input.Address).Must(a => a is null || a.ToAddress().FirstInvalidPart() is null).When(c => c.Input is not null)
            .WithErrorCode("validation.address_invalid").WithMessage("The national address has a part in the wrong format.");
    }
}

internal sealed class NameFamiliesValidator : AbstractValidator<NameFamiliesQuery>
{
    public NameFamiliesValidator() => RuleFor(q => q.Ids).AtMostIds();
}
