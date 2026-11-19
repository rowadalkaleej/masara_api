using FluentValidation;
using Identity.Contracts.Users;
using Identity.Domain.Users;

namespace Identity.Application.Features.Users;

internal sealed class CreateUserValidator : AbstractValidator<CreateUserCommand>
{
    public CreateUserValidator()
    {
        RuleFor(c => c.FullName).NotEmpty().MaximumLength(ApplicationUser.FullNameMaxLength);
        RuleFor(c => c.Email).NotEmpty().EmailAddress().MaximumLength(ApplicationUser.EmailMaxLength);
        RuleFor(c => c.PhoneNumber).MaximumLength(32);
        RuleFor(c => c.PreferredLanguage).Must(l => l is null or "ar" or "en").WithErrorCode("validation.invalid");
        RuleFor(c => c.Assignments).NotNull();
    }
}

internal sealed class UpdateUserValidator : AbstractValidator<UpdateUserCommand>
{
    public UpdateUserValidator()
    {
        RuleFor(c => c.FullName).NotEmpty().MaximumLength(ApplicationUser.FullNameMaxLength);
        RuleFor(c => c.Email).NotEmpty().EmailAddress().MaximumLength(ApplicationUser.EmailMaxLength);
        RuleFor(c => c.PhoneNumber).MaximumLength(32);
        RuleFor(c => c.PreferredLanguage).Must(l => l is null or "ar" or "en").WithErrorCode("validation.invalid");
    }
}
