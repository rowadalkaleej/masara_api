using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>A file attached to an IEP. The IEP, or the part of it that the file is of, has one of a kind at a time, and the ones before it stay as
/// history.</summary>
internal abstract class IepFile : IAuditable
{
    public const int FileNameMaxLength = 200;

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

    /// <summary>Null for the one that is there now.</summary>
    public DateTimeOffset? ReplacedAt { get; private set; }

    /// <summary>Fills in a new row.</summary>
    public void Attach(Guid iepId, string fileName, string contentType, long sizeBytes, string storageKey, Guid by, DateTimeOffset now)
    {
        (Id, IepId) = (Guid.CreateVersion7(), iepId);
        (FileName, ContentType, SizeBytes, StorageKey) = (fileName, contentType, sizeBytes, storageKey);
        (AttachedBy, AttachedAt) = (by, now);
    }

    public void Replace(DateTimeOffset now) => ReplacedAt = now;
}

/// <summary>Somebody opened a file of an IEP. A log.</summary>
internal abstract class IepFileOpening
{
    public Guid Id { get; private set; }
    public Guid FileId { get; private set; }
    public Guid OpenedBy { get; private set; }
    public DateTimeOffset OpenedAt { get; private set; }

    /// <summary>Fills in a new row.</summary>
    public void Log(Guid fileId, Guid by, DateTimeOffset now) => (Id, FileId, OpenedBy, OpenedAt) = (Guid.CreateVersion7(), fileId, by, now);
}
