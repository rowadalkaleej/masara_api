using FluentValidation;
using Identity.Contracts.Users;
using Identity.Domain.Users;
using SharedKernel.People;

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
        RuleFor(p => p.Person!).SetValidator(new PersonFieldsValidator()).When(p => p.Person is not null);
    }
}

internal sealed class PersonFieldsValidator : AbstractValidator<PersonFields>
{
    public PersonFieldsValidator()
    {
        RuleForEach(p => new[] { p.FirstNameAr, p.FatherNameAr, p.GrandfatherNameAr, p.FamilyNameAr, p.FirstNameEn, p.FatherNameEn, p.GrandfatherNameEn, p.FamilyNameEn })
            .MaximumLength(ApplicationUser.NamePartMaxLength).OverridePropertyName("Name");
        RuleFor(p => p.IdType).Must(t => t is null || Enum.TryParse(t, ignoreCase: true, out IdDocumentType v) && Enum.IsDefined(v))
            .WithErrorCode("validation.invalid");
        RuleFor(p => p.IdExpiryDate).GreaterThanOrEqualTo(p => p.IdIssueDate).When(p => p.IdIssueDate is not null && p.IdExpiryDate is not null)
            .WithErrorCode("validation.invalid");
        RuleFor(p => p.Employer).MaximumLength(ApplicationUser.EmployerMaxLength);
        RuleFor(p => p.AlternatePhone).MaximumLength(ApplicationUser.PhoneMaxLength);
        RuleFor(p => p.HomePhone).MaximumLength(ApplicationUser.PhoneMaxLength);
        RuleFor(p => p.WorkPhone).MaximumLength(ApplicationUser.PhoneMaxLength);
        RuleFor(p => p.Address).Must(a => a is null || a.ToAddress().FirstInvalidPart() is null)
            .WithErrorCode("validation.address_invalid").WithMessage("The national address has a part in the wrong format.");
    }
}
