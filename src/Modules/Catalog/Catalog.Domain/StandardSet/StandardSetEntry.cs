using SharedKernel;

namespace Catalog.Domain.StandardSet;

/// <summary>Marks a catalog entry as part of the standard set: offered to every student, whatever their diagnoses. The
/// mark is kept beside the entry, so editing the entry never drops it.</summary>
internal sealed class StandardSetEntry : IAuditable
{
    private StandardSetEntry()
    {
    }

    /// <summary>The marked definition, of any entry kind of the special education catalog.</summary>
    public Guid DefinitionId { get; private set; }

    public DateTimeOffset AddedAt { get; private set; }
    public Guid? AddedBy { get; private set; }

    internal static StandardSetEntry Create(Guid definitionId, DateTimeOffset now, Guid? by) =>
        new() { DefinitionId = definitionId, AddedAt = now, AddedBy = by };
}
