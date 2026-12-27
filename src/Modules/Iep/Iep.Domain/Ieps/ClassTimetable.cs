using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>The timetable of the student's regular class, attached to an IEP as a file. An IEP has one at a time, and the ones before it
/// stay as history.</summary>
internal sealed class ClassTimetable : IAuditable
{
    public const int FileNameMaxLength = 200;

    private ClassTimetable()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }

    [AuditIgnore]
    public string FileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }

    [AuditIgnore]
    public string StorageKey { get; private set; } = string.Empty;
    public Guid AttachedBy { get; private set; }
    public DateTimeOffset AttachedAt { get; private set; }

    /// <summary>Null for the one the IEP has now.</summary>
    public DateTimeOffset? ReplacedAt { get; private set; }

    public static ClassTimetable Attach(Guid iepId, string fileName, string contentType, long sizeBytes, string storageKey, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        IepId = iepId,
        FileName = fileName,
        ContentType = contentType,
        SizeBytes = sizeBytes,
        StorageKey = storageKey,
        AttachedBy = by,
        AttachedAt = now,
    };

    public void Replace(DateTimeOffset now) => ReplacedAt = now;
}

/// <summary>Somebody opened the file. A log.</summary>
internal sealed class ClassTimetableOpening
{
    private ClassTimetableOpening()
    {
    }

    public Guid Id { get; private set; }
    public Guid ClassTimetableId { get; private set; }
    public Guid OpenedBy { get; private set; }
    public DateTimeOffset OpenedAt { get; private set; }

    public static ClassTimetableOpening Of(Guid classTimetableId, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        ClassTimetableId = classTimetableId,
        OpenedBy = by,
        OpenedAt = now,
    };
}
