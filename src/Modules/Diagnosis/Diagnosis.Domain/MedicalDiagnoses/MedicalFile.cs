using SharedKernel;

namespace Diagnosis.Domain.MedicalDiagnoses;

/// <summary>What a file is. Stored by name. Only <see cref="Report"/> ends the missing report.</summary>
internal enum MedicalFileKind
{
    Report,
    AssessmentReport,
    ScoreSheet,
    Audiogram,
    EyeReport,
    GeneticTest,
    Translation,
    Other,
}

/// <summary>
/// A file attached to a medical diagnosis. It is never changed and never deleted. The audit log says who attached a file
/// to which record and when, without its name, its storage key and its kind: an audiogram tells the condition.
/// </summary>
internal sealed class MedicalFile : IAuditable
{
    public const int FileNameMaxLength = 200;

    private MedicalFile()
    {
    }

    public Guid Id { get; private set; }
    public Guid MedicalDiagnosisId { get; private set; }

    [AuditIgnore]
    public MedicalFileKind Kind { get; private set; }

    [AuditIgnore]
    public string FileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }

    [AuditIgnore]
    public string StorageKey { get; private set; } = string.Empty;
    public Guid AttachedBy { get; private set; }
    public DateTimeOffset AttachedAt { get; private set; }

    public static MedicalFile Attach(
        Guid medicalDiagnosisId, MedicalFileKind kind, string fileName, string contentType, long sizeBytes, string storageKey, Guid by,
        DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        MedicalDiagnosisId = medicalDiagnosisId,
        Kind = kind,
        FileName = fileName,
        ContentType = contentType,
        SizeBytes = sizeBytes,
        StorageKey = storageKey,
        AttachedBy = by,
        AttachedAt = now,
    };
}

/// <summary>Somebody opened a medical file, or a guardian's upload that waits to become one. A log: a row is added each time
/// the file is served, and never changed. It names one of the two; the log of a file that was an upload has the rows of
/// both.</summary>
internal sealed class MedicalFileOpening
{
    private MedicalFileOpening()
    {
    }

    public Guid Id { get; private set; }
    public Guid? MedicalFileId { get; private set; }
    public Guid? GuardianUploadId { get; private set; }
    public Guid OpenedBy { get; private set; }
    public DateTimeOffset OpenedAt { get; private set; }

    public static MedicalFileOpening Of(Guid medicalFileId, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        MedicalFileId = medicalFileId,
        OpenedBy = by,
        OpenedAt = now,
    };

    public static MedicalFileOpening OfUpload(Guid guardianUploadId, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        GuardianUploadId = guardianUploadId,
        OpenedBy = by,
        OpenedAt = now,
    };
}
