namespace Iep.Contracts.Ieps;

/// <summary>A file of an IEP: the class timetable, the signed copy of the team meeting, or the file of a review.</summary>
/// <param name="ReplacedAt">Null for the one that is there now.</param>
public sealed record IepFileItem(
    Guid Id, string FileName, string ContentType, long SizeBytes, IepPerson AttachedBy, DateTimeOffset AttachedAt, DateTimeOffset? ReplacedAt)
{
    /// <summary>What a file of an IEP can have at most.</summary>
    public const int MaxBytes = 10 * 1024 * 1024;
}

public sealed record IepFileContent(Stream Content, string ContentType, string FileName);

public sealed record IepFileOpeningItem(IepPerson OpenedBy, DateTimeOffset OpenedAt);
