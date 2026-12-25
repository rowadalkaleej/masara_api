using BuildingBlocks.Files;
using BuildingBlocks.Validation;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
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
        if (content.Length > AttachMedicalFileCommand.MaxBytes)
        {
            return DiagnosisErrors.MedicalFileTooLarge;
        }

        if (DocumentContentSniffer.Detect(content.AsSpan(0, Math.Min(content.Length, DocumentContentSniffer.HeaderLength))) is { } type)
        {
            return type;
        }

        if (kind is null || !WorkbookContentSniffer.IsWorkbook(content))
        {
            return DiagnosisErrors.MedicalFileType;
        }

        return kind == MedicalFileKind.AssessmentReport ? WorkbookContentSniffer.Xlsx : DiagnosisErrors.ExcelOnlyForAssessmentReport;
    }

    /// <summary>The stored file for the one who may open it, null when the storage does not have it. The log is written first:
    /// without it nothing is served. The command that finds no file fails, which takes the log entry back with its
    /// transaction.</summary>
    public static async Task<MedicalFileContent?> OpenLoggedAsync(
        this DiagnosisDbContext db, IFileStorage files, MedicalFileOpening opening, string storageKey, string contentType, string fileName, CancellationToken ct)
    {
        db.MedicalFileOpenings.Add(opening);
        await db.SaveChangesAsync(ct);
        return await files.OpenReadAsync(storageKey, ct) is { } stored ? new MedicalFileContent(stored.Content, contentType, fileName) : null;
    }
}
