using SharedKernel;

namespace Diagnosis.Domain.MedicalDiagnoses;

/// <summary>
/// A medical report a guardian sent for their own child. It waits, apart from the medical files, so that nothing that counts
/// can see it. A Supervisor accepts it once, as a file of a medical diagnosis: that file has the same stored content. It is
/// never deleted, and nothing else happens to it. The audit log says who sent it and who accepted it, without its name and
/// its storage key.
/// </summary>
internal sealed class GuardianUpload : IAuditable
{
    private GuardianUpload()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }

    [AuditIgnore]
    public string FileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }

    [AuditIgnore]
    public string StorageKey { get; private set; } = string.Empty;
    public Guid UploadedBy { get; private set; }
    public DateTimeOffset UploadedAt { get; private set; }

    /// <summary>The three parts of the acceptance are filled together. Until then the upload waits.</summary>
    public Guid? AcceptedBy { get; private set; }
    public DateTimeOffset? AcceptedAt { get; private set; }
    public Guid? MedicalFileId { get; private set; }
    public uint Version { get; private set; }

    public static GuardianUpload Send(
        Guid studentId, string fileName, string contentType, long sizeBytes, string storageKey, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        StudentId = studentId,
        FileName = fileName,
        ContentType = contentType,
        SizeBytes = sizeBytes,
        StorageKey = storageKey,
        UploadedBy = by,
        UploadedAt = now,
    };

    /// <summary>The file it becomes on the medical diagnosis, attached by the one who accepts. Once.</summary>
    public Result<MedicalFile> Accept(Guid medicalDiagnosisId, MedicalFileKind kind, Guid by, DateTimeOffset now)
    {
        if (AcceptedAt is not null)
        {
            return DiagnosisErrors.UploadAlreadyAccepted;
        }

        var file = MedicalFile.Attach(medicalDiagnosisId, kind, FileName, ContentType, SizeBytes, StorageKey, by, now);
        AcceptedBy = by;
        AcceptedAt = now;
        MedicalFileId = file.Id;
        return file;
    }
}
