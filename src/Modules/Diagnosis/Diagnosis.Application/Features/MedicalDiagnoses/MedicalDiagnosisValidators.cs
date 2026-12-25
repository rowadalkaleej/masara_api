using BuildingBlocks.Validation;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain.MedicalDiagnoses;
using FluentValidation;

namespace Diagnosis.Application.Features.MedicalDiagnoses;

internal sealed class AddMedicalDiagnosisValidator : AbstractValidator<AddMedicalDiagnosisCommand>
{
    // The input is the whole body, so its fields are named without a prefix.
    public AddMedicalDiagnosisValidator(TodayReads today) =>
        RuleFor(c => c.Input).SetValidator(c => MedicalDiagnosisInputRules.Validator(ct => today.ForStudentAsync(c.StudentId, ct)))
            .OverridePropertyName(string.Empty);
}

internal static class MedicalDiagnosisInputRules
{
    /// <summary>The checks of what is entered for a medical diagnosis, on its own or with a guardian's upload.
    /// <paramref name="today"/> gives the date at the school of the student.</summary>
    public static IValidator<MedicalDiagnosisInput> Validator(Func<CancellationToken, Task<DateOnly>> today)
    {
        InlineValidator<MedicalDiagnosisInput> v = [];
        v.RuleFor(i => i.DiagnosisId).NotEmpty();
        v.RuleFor(i => i.Severity).Must(EnumNames.Has<SeverityAsWritten>).WithErrorCode(ValidationErrorCodes.Invalid);
        v.RuleFor(i => i.ReportCode).MaximumLength(MedicalDiagnosis.ReportCodeMaxLength);
        v.RuleFor(i => i.DiagnosedOn).MustAsync(NotInTheFutureAsync).WithErrorCode(ValidationErrorCodes.Range);
        v.RuleFor(i => i.BodyType).Must(EnumNames.Has<DiagnosingBodyType>).WithErrorCode(ValidationErrorCodes.Invalid);
        v.RuleFor(i => i.BodyName).MaximumLength(MedicalDiagnosis.NameMaxLength);
        v.RuleFor(i => i.ProfessionalName).MaximumLength(MedicalDiagnosis.NameMaxLength);
        v.RuleFor(i => i.ReportNumber).MaximumLength(MedicalDiagnosis.ReportNumberMaxLength);
        v.RuleFor(i => i.ReportDate).MustAsync(NotInTheFutureAsync).WithErrorCode(ValidationErrorCodes.Range);
        v.RuleFor(i => i.Recommendations).MaximumLength(MedicalDiagnosis.TextMaxLength);
        v.RuleFor(i => i.Notes).MaximumLength(MedicalDiagnosis.TextMaxLength);
        return v;

        async Task<bool> NotInTheFutureAsync(DateOnly? date, CancellationToken ct) => date is null || date <= await today(ct);
    }
}

internal static class EnumNames
{
    /// <summary>One of the names (a number is not one), or nothing.</summary>
    public static bool Has<TEnum>(string? value) where TEnum : struct, Enum =>
        value is null || Enum.GetNames<TEnum>().Contains(value, StringComparer.Ordinal);
}
