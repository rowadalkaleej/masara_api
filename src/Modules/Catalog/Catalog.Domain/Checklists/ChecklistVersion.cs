using SharedKernel;

namespace Catalog.Domain.Checklists;

/// <summary>
/// One version of a checklist. The highest number is the current one. Its items are read from the catalog as they are
/// today, until a diagnosis starts with the version or a loaded one follows it: from then on it holds its own copy and
/// never changes.
/// </summary>
internal sealed class ChecklistVersion : IAuditable
{
    private ChecklistVersion()
    {
    }

    public Guid ChecklistId { get; private set; }

    /// <summary>1, 2, 3, …</summary>
    public int Number { get; private set; }

    /// <summary>JSON array, in the order of the checklist: the section, the skill item and the objective of each item.</summary>
    public string Items { get; private set; } = "[]";

    /// <summary>JSON: the checklist and its items as they were when the version was frozen. Null while it can change.</summary>
    public string? Content { get; private set; }

    /// <summary>When the first diagnosis started with it.</summary>
    public DateTimeOffset? UsedAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }

    public uint Version { get; private set; }

    internal static ChecklistVersion Create(Guid checklistId, int number, string items, DateTimeOffset now, Guid? by) =>
        new() { ChecklistId = checklistId, Number = number, Items = items, CreatedAt = now, CreatedBy = by };

    /// <summary>A hand edit in place.</summary>
    internal void SetItems(string items) =>
        Items = Content is null ? items : throw new InvalidOperationException($"Version {Number} of checklist {ChecklistId} is frozen.");

    /// <summary>A new version is loaded over it: it keeps what it holds now, used or not.</summary>
    internal void Freeze(string content) => Content ??= content;

    /// <summary>A diagnosis started with it: it keeps what it holds now.</summary>
    internal void Use(string content, DateTimeOffset at)
    {
        Freeze(content);
        UsedAt ??= at;
    }
}
