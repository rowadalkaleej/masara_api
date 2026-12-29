using System.Linq.Expressions;
using Iep.Domain.Ieps;

namespace Iep.Domain.Sessions;

/// <summary>What a file of a session is, by the names of the catalog. Stored and sent by name.</summary>
internal enum SessionFileKind
{
    Audio,
    Video,
    Photo,
    ReportFile,
}

/// <summary>A file of one session (glossary: Session file). Removed before the signature, its row goes, and its content with it. Removed after it, both stay
/// (glossary: Removed file). Not audited, for the reasons of <see cref="Session"/>.</summary>
internal sealed class SessionFile
{
    /// <summary>Whatever lists, counts, shows or sends the files of a session asks this first.</summary>
    public static readonly Expression<Func<SessionFile, bool>> IsThere = f => f.RemovedAt == null;

    private SessionFile()
    {
    }

    public Guid Id { get; private set; }
    public Guid SessionId { get; private set; }
    public SessionFileKind Kind { get; private set; }
    public string FileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public string StorageKey { get; private set; } = string.Empty;
    public Guid AddedBy { get; private set; }
    public DateTimeOffset AddedAt { get; private set; }

    /// <summary>The session was signed when it came.</summary>
    public bool IsAddedAfterSigning { get; private set; }

    /// <summary>A Supervisor shows it to the guardians. They see it only while they read the session, too.</summary>
    public bool IsShownToGuardians { get; private set; }

    /// <summary>They were told that it is there to see, since it is shown. That waits until they read the session.</summary>
    public bool AreGuardiansTold { get; private set; }

    /// <summary>Since then it is hidden from the session, and only whoever may change the IEP opens it.</summary>
    public DateTimeOffset? RemovedAt { get; private set; }

    /// <summary>The Supervisor who removed it, or accepted that it goes.</summary>
    public Guid? RemovedBy { get; private set; }

    public static SessionFile Of(
        Session session, SessionFileKind kind, string fileName, string contentType, long sizeBytes, string storageKey, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        SessionId = session.Id,
        Kind = kind,
        FileName = fileName,
        ContentType = contentType,
        SizeBytes = sizeBytes,
        StorageKey = storageKey,
        AddedBy = by,
        AddedAt = now,
        IsAddedAfterSigning = session.IsSigned,
    };

    public void ShowToGuardians(bool isShown) => (IsShownToGuardians, AreGuardiansTold) = (isShown, false);

    public void TellGuardians() => AreGuardiansTold = true;

    public void Remove(Guid by, DateTimeOffset now) => (RemovedBy, RemovedAt) = (by, now);
}

/// <summary>Somebody opened a file of a session, a guardian too. A log that stays when the file is removed, and also when the session is: it names both only by their
/// ids, and says of the file no more than its kind. It goes with the data of the student.</summary>
internal sealed class SessionFileOpening : IepFileOpening
{
    public Guid StudentId { get; private set; }
    public Guid SessionId { get; private set; }
    public SessionFileKind Kind { get; private set; }

    public static SessionFileOpening Of(SessionFile file, Guid studentId, Guid by, DateTimeOffset now)
    {
        SessionFileOpening opening = new() { StudentId = studentId, SessionId = file.SessionId, Kind = file.Kind };
        opening.Log(file.Id, by, now);
        return opening;
    }
}

/// <summary>A file of a kind that a Supervisor requires in one session, beside those of its session forms (glossary: Required file).</summary>
internal sealed class RequiredFile
{
    private RequiredFile()
    {
    }

    public Guid Id { get; private set; }
    public Guid SessionId { get; private set; }
    public SessionFileKind Kind { get; private set; }
    public Guid RequiredBy { get; private set; }
    public DateTimeOffset RequiredAt { get; private set; }

    public static RequiredFile Of(Guid sessionId, SessionFileKind kind, Guid by, DateTimeOffset now) =>
        new() { Id = Guid.CreateVersion7(), SessionId = sessionId, Kind = kind, RequiredBy = by, RequiredAt = now };
}

/// <summary>That a file is to go from a signed session (glossary: Proposed removal), whatever became of it. It is the record of a removed file. Not audited,
/// like the file.</summary>
internal sealed class SessionFileRemoval
{
    private SessionFileRemoval()
    {
    }

    public Guid Id { get; private set; }
    public Guid SessionId { get; private set; }

    /// <summary>The log of who opened the file has it too. Of one that was removed before the content was kept there is no row.</summary>
    public Guid FileId { get; private set; }
    public SessionFileKind Kind { get; private set; }

    /// <summary>While it waits the file is there as before.</summary>
    public SessionChangeStatus Status { get; private set; }

    /// <summary>Who proposed it, or the Supervisor who removed the file.</summary>
    public Guid MadeBy { get; private set; }
    public DateTimeOffset MadeAt { get; private set; }
    public string Reason { get; private set; } = string.Empty;

    /// <summary>As on <see cref="SessionChange"/>, like the next three.</summary>
    public Guid? DecidedBy { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public string? RejectReason { get; private set; }
    public SystemRejection? RejectCode { get; private set; }

    /// <param name="status">Waiting, or Applied when who makes it may remove the file at once.</param>
    public static SessionFileRemoval Of(SessionFile file, SessionChangeStatus status, string reason, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        SessionId = file.SessionId,
        FileId = file.Id,
        Kind = file.Kind,
        Status = status,
        MadeBy = by,
        MadeAt = now,
        Reason = reason,
    };

    public void Accept(Guid by, DateTimeOffset now) => (Status, DecidedBy, DecidedAt) = (SessionChangeStatus.Accepted, by, now);

    public void Reject(string reason, Guid by, DateTimeOffset now) =>
        (Status, RejectReason, DecidedBy, DecidedAt) = (SessionChangeStatus.Rejected, reason, by, now);

    /// <summary>By the system, because the IEP ended while it waited.</summary>
    public void RejectAsEnded(DateTimeOffset now) =>
        (Status, RejectCode, DecidedAt) = (SessionChangeStatus.Rejected, SystemRejection.IepEnded, now);
}
