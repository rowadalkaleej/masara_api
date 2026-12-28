using FluentValidation;
using Students.Contracts.Students;
using Students.Domain.Students;

namespace Students.Application.Features.Students;

internal sealed class StudentInputValidator : AbstractValidator<StudentInput>
{
    private static readonly string[] Languages = ["Arabic", "English", "Other"];

    public StudentInputValidator()
    {
        RuleFor(i => i.NameAr).NotNull();
        RuleFor(i => i.NameAr!.First).NotEmpty().When(i => i.NameAr is not null).OverridePropertyName("NameAr.First");
        RuleFor(i => i.NameAr!.Family).NotEmpty().When(i => i.NameAr is not null).OverridePropertyName("NameAr.Family");
        RuleForEach(i => Parts(i)).MaximumLength(FourPartName.PartMaxLength).OverridePropertyName("Name");
        RuleFor(i => i.Gender).Must(g => StudentMapping.TryParse(g, out StudentGender _)).WithErrorCode("validation.invalid");
        RuleFor(i => i.NationalityId).NotEmpty();
        RuleFor(i => i.IdType).Must(t => StudentMapping.TryParse(t, out StudentIdType _)).WithErrorCode("validation.invalid");
        RuleFor(i => i.IdNumber).NotEmpty().Matches("^[A-Za-z0-9]{1,20}$").WithErrorCode("validation.invalid");
        RuleFor(i => i.IdExpiryDate).GreaterThanOrEqualTo(i => i.IdIssueDate).When(i => i.IdIssueDate is not null && i.IdExpiryDate is not null)
            .WithErrorCode("validation.invalid");
        RuleFor(i => i.DateOfBirth).NotNull().Must(d => d is null || d.Value.Year is >= 1990 and <= 2100).WithErrorCode("validation.invalid");
        RuleFor(i => i.Passport!.Number).MaximumLength(Student.IdNumberMaxLength).When(i => i.Passport is not null);
        RuleFor(i => i.Passport!.ExpiryDate).GreaterThanOrEqualTo(i => i.Passport!.IssueDate)
            .When(i => i.Passport is { IssueDate: not null, ExpiryDate: not null }).WithErrorCode("validation.invalid");
        RuleFor(i => i.PrimaryLanguage).Must(l => l is null || Languages.Contains(l)).WithErrorCode("validation.invalid");
        RuleForEach(i => Texts(i))
            .MaximumLength(Student.TextMaxLength).OverridePropertyName("Text");
        RuleForEach(i => new[] { i.Mobile, i.HomePhone, i.WorkPhone }).MaximumLength(32).OverridePropertyName("Phone");
        RuleFor(i => i.Email).EmailAddress().MaximumLength(256).When(i => !string.IsNullOrWhiteSpace(i.Email));
        RuleFor(i => i.PoBox).MaximumLength(30);
        RuleFor(i => i.Address).Must(a => a is null || a.ToAddress().FirstInvalidPart() is null)
            .WithErrorCode("validation.address_invalid").WithMessage("The national address has a part in the wrong format.");
        RuleFor(i => i.Social!.SiblingOrder).InclusiveBetween(1, 30).When(i => i.Social?.SiblingOrder is not null);
        RuleForEach(i => i.Social!.LeisureActivities).MaximumLength(Student.TextMaxLength).When(i => i.Social?.LeisureActivities is not null);
        RuleForEach(i => Social(i)).MaximumLength(Student.NoteMaxLength).OverridePropertyName("Social");
        RuleFor(i => i.Notes).MaximumLength(Student.NoteMaxLength);
    }

    private static IEnumerable<string?> Parts(StudentInput i) =>
    [
        i.NameAr?.First, i.NameAr?.Father, i.NameAr?.Grandfather, i.NameAr?.Family,
        i.NameEn?.First, i.NameEn?.Father, i.NameEn?.Grandfather, i.NameEn?.Family,
    ];

    private static IEnumerable<string?> Texts(StudentInput i) =>
        [i.BirthCity, i.BirthRegion, i.PrimaryLanguageOther, i.Race, i.PriorSchooling, i.Passport?.IssuePlace];

    private static IEnumerable<string?> Social(StudentInput i) => i.Social is not { } s
        ? []
        : [s.LivesWith, s.PreviousEnvironment, s.CurrentEnvironment, s.InterestsAndHobbies, s.GuardianObservations, s.SocialWorkerObservations, s.ResearcherName];
}

internal sealed class RegisterStudentValidator : AbstractValidator<RegisterStudentCommand>
{
    public RegisterStudentValidator()
    {
        RuleFor(c => c.Student).NotNull().SetValidator(new StudentInputValidator());
        RuleFor(c => c.Status).Must(s => s is null || StudentMapping.TryParse(s, out StudentStatus st) && st != StudentStatus.Suspended).WithErrorCode("validation.invalid");
        RuleFor(c => c.Guardians!.Count).LessThanOrEqualTo(10).When(c => c.Guardians is not null).OverridePropertyName("Guardians");
        RuleFor(c => c.Guardians).Must(g => g is null || g.Count(x => x.Link?.IsPrimary == true) <= 1)
            .WithErrorCode("students.guardians.primary_required").WithMessage("Choose one primary guardian.");
        RuleForEach(c => c.Guardians).SetValidator(new Families.NewGuardianInputValidator());
    }
}

internal sealed class UpdateStudentValidator : AbstractValidator<UpdateStudentCommand>
{
    public UpdateStudentValidator() => RuleFor(c => c.Student).NotNull().SetValidator(new StudentInputValidator());
}

internal sealed class SetStudentStatusValidator : AbstractValidator<SetStudentStatusCommand>
{
    public SetStudentStatusValidator() =>
        RuleFor(c => c.Status).Must(s => StudentMapping.TryParse(s, out StudentStatus st) && st != StudentStatus.Suspended).WithErrorCode("validation.invalid");
}

internal sealed class PreviousSchoolInputValidator : AbstractValidator<PreviousSchoolInput>
{
    public PreviousSchoolInputValidator()
    {
        RuleFor(p => p.SchoolName).NotEmpty().MaximumLength(StudentPreviousSchool.NameMaxLength);
        RuleForEach(p => new[] { p.Location, p.CurriculumType }).MaximumLength(Student.TextMaxLength).OverridePropertyName("Text");
        RuleFor(p => p.LicenceNumber).MaximumLength(50);
        RuleFor(p => p.Year).MaximumLength(30);
        RuleFor(p => p.LastGrade).MaximumLength(50);
        RuleFor(p => p.Average).InclusiveBetween(0, 100).When(p => p.Average is not null);
    }
}

internal sealed class AddPreviousSchoolValidator : AbstractValidator<AddPreviousSchoolCommand>
{
    public AddPreviousSchoolValidator() => RuleFor(c => c.Input).NotNull().SetValidator(new PreviousSchoolInputValidator());
}

internal sealed class UpdatePreviousSchoolValidator : AbstractValidator<UpdatePreviousSchoolCommand>
{
    public UpdatePreviousSchoolValidator() => RuleFor(c => c.Input).NotNull().SetValidator(new PreviousSchoolInputValidator());
}
