using BuildingBlocks.Files;
using BuildingBlocks.Validation;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain;
using Diagnosis.Domain.MedicalDiagnoses;
using FluentValidation;
using SharedKernel;

namespace Diagnosis.Application.Features.MedicalDiagnoses;

/// <summary>What a medical file may be, whoever sends it.</summary>
internal static class MedicalFileRules
{
    public const string Unnamed = "file";

    public static IRuleBuilderOptions<T, string?> IsMedicalFileKind<T>(this IRuleBuilder<T, string?> rule) =>
        rule.NotEmpty().Must(EnumNames.Has<MedicalFileKind>).WithErrorCode(ValidationErrorCodes.Invalid);

    public static IRuleBuilderOptions<T, byte[]> IsUploadedFile<T>(this IRuleBuilder<T, byte[]> rule) => rule.NotEmpty().OverridePropertyName("file");

    /// <summary>The type of the file, read from its content, when it is not too large and of an accepted type. An Excel
    /// workbook is one only for an assessment report. A guardian says no kind (null), so theirs never is.</summary>
    public static Result<string> TypeOf(byte[] content, MedicalFileKind? kind)
    {
        Result<string> type = Uploads.DocumentTypeOf(
            content, AttachMedicalFileCommand.MaxBytes, DiagnosisErrors.MedicalFileTooLarge, DiagnosisErrors.MedicalFileType);
        if (type.Error != DiagnosisErrors.MedicalFileType || kind is null || !WorkbookContentSniffer.IsWorkbook(content))
        {
            return type;
        }

        return kind == MedicalFileKind.AssessmentReport ? WorkbookContentSniffer.Xlsx : DiagnosisErrors.ExcelOnlyForAssessmentReport;
    }
}
