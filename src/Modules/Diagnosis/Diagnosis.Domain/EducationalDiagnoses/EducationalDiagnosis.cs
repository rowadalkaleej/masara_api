using SharedKernel;

namespace Diagnosis.Domain.EducationalDiagnoses;

/// <summary>Stored by name, so the re-diagnosis is added without touching the rows.</summary>
internal enum EducationalDiagnosisPurpose
{
    FirstDiagnosis,
}

/// <summary>Stored by name. The spec's other states (Submitted, Approved, Cancelled) come with the sections.</summary>
internal enum EducationalDiagnosisState
{
    InProgress,
}

/// <summary>
/// The school team's assessment of a student (glossary: Educational diagnosis, التشخيص التربوي). For now it starts from
/// an accepted referral and holds the guardian choice; the consent is a record of its own, which no step checks.
/// </summary>
internal sealed class EducationalDiagnosis : IAuditable
{
    private EducationalDiagnosis()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }
    public Guid ReferralId { get; private set; }
    public EducationalDiagnosisPurpose Purpose { get; private set; }
    public EducationalDiagnosisState State { get; private set; }
    public Guid StartedBy { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }

    /// <summary>Whether the guardian is told that the diagnosis has started; null until the Supervisor chooses.</summary>
    public bool? TellGuardian { get; private set; }

    public Guid? TellGuardianBy { get; private set; }
    public DateTimeOffset? TellGuardianAt { get; private set; }
    public uint Version { get; private set; }

    public static EducationalDiagnosis StartFirst(Guid studentId, Guid referralId, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        StudentId = studentId,
        ReferralId = referralId,
        Purpose = EducationalDiagnosisPurpose.FirstDiagnosis,
        State = EducationalDiagnosisState.InProgress,
        StartedBy = by,
        StartedAt = now,
    };

    /// <summary>A "no" can become a "yes" later. A "yes" is final, because the message has gone out.</summary>
    public Result ChooseTellGuardian(bool tell, Guid by, DateTimeOffset now)
    {
        if (TellGuardian == true)
        {
            return DiagnosisErrors.GuardianAlreadyTold;
        }

        TellGuardian = tell;
        TellGuardianBy = by;
        TellGuardianAt = now;
        return Result.Success();
    }
}

/// <summary>
/// The guardian's paper consent, filed with its date and a scan so it can be found later. Optional, and nothing checks
/// it. Saving again replaces it. The audit log says who and when, without the file name and the storage key.
/// </summary>
internal sealed class ConsentOnFile : IAuditable
{
    public const int FileNameMaxLength = 200;

    private ConsentOnFile()
    {
    }

    public Guid EducationalDiagnosisId { get; private set; }
    public DateOnly ConsentDate { get; private set; }

    [AuditIgnore]
    public string FileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }

    [AuditIgnore]
    public string StorageKey { get; private set; } = string.Empty;
    public Guid RecordedBy { get; private set; }
    public DateTimeOffset RecordedAt { get; private set; }
    public uint Version { get; private set; }

    public static ConsentOnFile For(Guid educationalDiagnosisId) => new() { EducationalDiagnosisId = educationalDiagnosisId };

    public void Record(DateOnly date, string fileName, string contentType, long sizeBytes, string storageKey, Guid by, DateTimeOffset now)
    {
        ConsentDate = date;
        FileName = fileName;
        ContentType = contentType;
        SizeBytes = sizeBytes;
        StorageKey = storageKey;
        RecordedBy = by;
        RecordedAt = now;
    }
}