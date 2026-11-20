using FluentValidation;
using Identity.Contracts.Roles;
using Identity.Domain.Roles;

namespace Identity.Application.Features.Roles;

internal sealed class CreateRoleValidator : AbstractValidator<CreateRoleCommand>
{
    public CreateRoleValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(Role.NameMaxLength);
        RuleFor(c => c.NameEn).NotEmpty().MaximumLength(Role.NameMaxLength);
        RuleFor(c => c.Description).MaximumLength(Role.DescriptionMaxLength);
        RuleFor(c => c.Level).IsInEnum()
            .Must(l => l != Contracts.Access.AccessLevel.Platform).WithErrorCode("identity.roles.level_not_allowed");
        RuleFor(c => c.Permissions).NotNull();
    }
}

internal sealed class UpdateRoleValidator : AbstractValidator<UpdateRoleCommand>
{
    public UpdateRoleValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(Role.NameMaxLength);
        RuleFor(c => c.NameEn).NotEmpty().MaximumLength(Role.NameMaxLength);
        RuleFor(c => c.Description).MaximumLength(Role.DescriptionMaxLength);
    }
}

internal sealed class ReplaceRolePermissionsValidator : AbstractValidator<ReplaceRolePermissionsCommand>
{
    public ReplaceRolePermissionsValidator() => RuleFor(c => c.Permissions).NotNull();
}
