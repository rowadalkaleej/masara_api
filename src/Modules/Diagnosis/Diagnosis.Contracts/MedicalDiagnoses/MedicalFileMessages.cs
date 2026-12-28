using BuildingBlocks.Messaging;

namespace Diagnosis.Contracts.MedicalDiagnoses;

/// <summary><see cref="Kind"/>: <c>Report</c>, <c>AssessmentReport</c>, <c>ScoreSheet</c>, <c>Audiogram</c>, <c>EyeReport</c>,
/// <c>GeneticTest</c>, <c>Translation</c> or <c>Other</c>. <see cref="GuardianUpload"/>: set when a guardian sent the file. It was
/// then attached by the Supervisor who accepted it, at that moment. <see cref="IsHiddenFromGuardian"/>: the file itself; one of a
/// hidden record is hidden without it.</summary>
public sealed record MedicalFileItem(
    Guid Id, string Kind, string FileName, string ContentType, long SizeBytes, DiagnosisActor AttachedBy, DateTimeOffset AttachedAt,
    AcceptedGuardianUpload? GuardianUpload, bool IsHiddenFromGuardian);

/// <param name="OpenedBy">Null for a guardian whose account was erased since.</param>
public sealed record MedicalFileOpeningItem(DiagnosisActor? OpenedBy, DateTimeOffset OpenedAt);

/// <summary>A medical file opened for reading; the endpoint disposes the stream.</summary>
public sealed record MedicalFileContent(Stream Content, string ContentType, string FileName);

public sealed record AttachMedicalFileCommand(Guid MedicalDiagnosisId, string? Kind, string? FileName, byte[] Content) : ICommand<MedicalDiagnosisItem>
{
    public const int MaxBytes = 10 * 1024 * 1024;
}

/// <summary>A command, because opening a file writes who opened it.</summary>
public sealed record OpenMedicalFileCommand(Guid FileId) : ICommand<MedicalFileContent>;

/// <summary>The newest first.</summary>
public sealed record ListMedicalFileOpeningsQuery(Guid FileId) : IQuery<IReadOnlyList<MedicalFileOpeningItem>>;
