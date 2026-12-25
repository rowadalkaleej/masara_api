using SharedKernel;

namespace Diagnosis.Domain.Sections;

/// <summary>
/// The report of an outside licensed centre that a section is completed from. A new file is a new row and the one before it
/// stays as history, so the log of openings always says which file was opened. The audit log says who and when, without the
/// centre, the file name and the storage key.
/// </summary>
internal sealed class OutsideReport : IAuditable
{
    public const int CentreNameMaxLength = 200;
    public const int FileNameMaxLength = 200;

    private OutsideReport()
    {
    }

    public Guid Id { get; private set; }
    public Guid SectionId { get; private set; }

    [AuditIgnore]
    public string CentreName { get; private set; } = string.Empty;

    [AuditIgnore]
    public string FileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }

    [AuditIgnore]
    public string StorageKey { get; private set; } = string.Empty;
    public Guid AddedBy { get; private set; }
    public DateTimeOffset AddedAt { get; private set; }

    /// <summary>Null for the report the section has now.</summary>
    public DateTimeOffset? ReplacedAt { get; private set; }

    public static OutsideReport Attach(
        Guid sectionId, string centreName, string fileName, string contentType, long sizeBytes, string storageKey, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        SectionId = sectionId,
        CentreName = centreName.Trim(),
        FileName = fileName,
        ContentType = contentType,
        SizeBytes = sizeBytes,
        StorageKey = storageKey,
        AddedBy = by,
        AddedAt = now,
    };

    public void NameCentre(string centreName) => CentreName = centreName.Trim();

    public void Replace(DateTimeOffset now) => ReplacedAt = now;
}

/// <summary>Somebody opened an outside report. A log, like <see cref="MedicalDiagnoses.MedicalFileOpening"/>.</summary>
internal sealed class OutsideReportOpening
{
    private OutsideReportOpening()
    {
    }

    public Guid Id { get; private set; }
    public Guid OutsideReportId { get; private set; }
    public Guid OpenedBy { get; private set; }
    public DateTimeOffset OpenedAt { get; private set; }

    public static OutsideReportOpening Of(Guid outsideReportId, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        OutsideReportId = outsideReportId,
        OpenedBy = by,
        OpenedAt = now,
    };
}
