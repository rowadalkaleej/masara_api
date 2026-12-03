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
        RuleFor(c => c.Profile!).SetValidator(new UserProfileFieldsValidator()).When(c => c.Profile is not null);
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
        RuleFor(c => c.Profile!).SetValidator(new UserProfileFieldsValidator()).When(c => c.Profile is not null);
    }
}

internal sealed class UserProfileFieldsValidator : AbstractValidator<UserProfileFields>
{
    public UserProfileFieldsValidator()
    {
        RuleFor(p => p.FullNameEn).MaximumLength(ApplicationUser.FullNameMaxLength);
        RuleFor(p => p.Gender).Must(g => g is null || Enum.TryParse(g, ignoreCase: true, out Gender v) && Enum.IsDefined(v))
            .WithErrorCode("validation.invalid");
        RuleFor(p => p.EmployeeCode).Matches("^[A-Za-z0-9-]{1,20}$").When(p => !string.IsNullOrWhiteSpace(p.EmployeeCode))
            .WithErrorCode("validation.invalid");
        RuleFor(p => p.NationalId).MaximumLength(ApplicationUser.NationalIdMaxLength);
        RuleFor(p => p.JobTitle).MaximumLength(ApplicationUser.JobTitleMaxLength);
        RuleFor(p => p.Qualification).MaximumLength(ApplicationUser.QualificationMaxLength);
        RuleFor(p => p.HireDate).Must(d => d is null || d.Value.Year is >= 1950 and <= 2100).WithErrorCode("validation.invalid");
    }
}
