using BuildingBlocks.Validation;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain.MedicalDiagnoses;
using FluentValidation;

namespace Diagnosis.Application.Features.MedicalDiagnoses;

internal sealed class AddMedicalDiagnosisValidator : AbstractValidator<AddMedicalDiagnosisCommand>
{
    public AddMedicalDiagnosisValidator(TodayReads today)
    {
        RuleFor(c => c.Input.DiagnosisId).NotEmpty().OverridePropertyName("diagnosisId");
        RuleFor(c => c.Input.Severity).Must(EnumNames.Has<SeverityAsWritten>).WithErrorCode(ValidationErrorCodes.Invalid).OverridePropertyName("severity");
        RuleFor(c => c.Input.ReportCode).MaximumLength(MedicalDiagnosis.ReportCodeMaxLength).OverridePropertyName("reportCode");
        RuleFor(c => c.Input.DiagnosedOn).MustAsync(NotInTheFutureAsync).WithErrorCode(ValidationErrorCodes.Range).OverridePropertyName("diagnosedOn");
        RuleFor(c => c.Input.BodyType).Must(EnumNames.Has<DiagnosingBodyType>).WithErrorCode(ValidationErrorCodes.Invalid).OverridePropertyName("bodyType");
        RuleFor(c => c.Input.BodyName).MaximumLength(MedicalDiagnosis.NameMaxLength).OverridePropertyName("bodyName");
        RuleFor(c => c.Input.ProfessionalName).MaximumLength(MedicalDiagnosis.NameMaxLength).OverridePropertyName("professionalName");
        RuleFor(c => c.Input.ReportNumber).MaximumLength(MedicalDiagnosis.ReportNumberMaxLength).OverridePropertyName("reportNumber");
        RuleFor(c => c.Input.ReportDate).MustAsync(NotInTheFutureAsync).WithErrorCode(ValidationErrorCodes.Range).OverridePropertyName("reportDate");
        RuleFor(c => c.Input.Recommendations).MaximumLength(MedicalDiagnosis.TextMaxLength).OverridePropertyName("recommendations");
        RuleFor(c => c.Input.Notes).MaximumLength(MedicalDiagnosis.TextMaxLength).OverridePropertyName("notes");

        async Task<bool> NotInTheFutureAsync(AddMedicalDiagnosisCommand command, DateOnly? date, CancellationToken ct) =>
            date is null || date <= await today.ForStudentAsync(command.StudentId, ct);
    }
}

internal static class EnumNames
{
    /// <summary>One of the names (a number is not one), or nothing.</summary>
    public static bool Has<TEnum>(string? value) where TEnum : struct, Enum =>
        value is null || Enum.GetNames<TEnum>().Contains(value, StringComparer.Ordinal);
}
