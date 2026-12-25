using SharedKernel;

namespace BuildingBlocks.Definitions;

/// <summary>
/// New definitions that are loaded together and saved at once, by the caller. Many of them ask about the same few parents
/// and references: the batch remembers the answers. Every check still runs for every definition, against the saved ones and
/// against those of the batch.
/// </summary>
public sealed class DefinitionBatch
{
    /// <summary>What is wrong with a parent, for a new definition of a type.</summary>
    internal Dictionary<(string Type, Guid? ParentId), IReadOnlyList<FieldError>> ParentErrors { get; } = [];

    internal Dictionary<(string Type, Guid? ParentId), int> LastSequences { get; } = [];

    internal Dictionary<Guid, DefinitionSummary> Known { get; } = [];

    /// <summary>Every code of a type, saved or in the batch.</summary>
    internal Dictionary<string, HashSet<string>> Codes { get; } = new(StringComparer.Ordinal);

    private readonly HashSet<(string Type, Guid? ParentId, string Language, string Name)> names = [];

    internal bool HasName(string type, Guid? parentId, string nameAr, string nameEn) =>
        names.Contains((type, parentId, "ar", nameAr.ToUpperInvariant())) || names.Contains((type, parentId, "en", nameEn.ToUpperInvariant()));

    internal void Add(ReferenceDefinition definition)
    {
        Codes[definition.Type].Add(definition.Code);
        names.Add((definition.Type, definition.ParentId, "ar", definition.NameAr.ToUpperInvariant()));
        names.Add((definition.Type, definition.ParentId, "en", definition.NameEn.ToUpperInvariant()));
        LastSequences[(definition.Type, definition.ParentId)] = definition.Sequence;
        Known[definition.Id] = definition.ToSummary(true);
    }

    /// <summary>Once its definitions are saved and before any change outside of it, which may change an answer.</summary>
    public void Clear()
    {
        Codes.Clear();
        names.Clear();
        ParentErrors.Clear();
        LastSequences.Clear();
        Known.Clear();
    }

    /// <summary>The directory, asked once for each definition.</summary>
    internal sealed class Directory(DefinitionBatch batch, IDefinitionDirectory inner) : IDefinitionDirectory
    {
        public async Task<IReadOnlyList<DefinitionSummary>> GetManyAsync(IEnumerable<Guid> ids, CancellationToken ct = default)
        {
            Guid[] wanted = [.. ids.Distinct()];
            foreach (DefinitionSummary found in await inner.GetManyAsync(wanted.Where(id => !batch.Known.ContainsKey(id)), ct))
            {
                batch.Known[found.Id] = found;
            }

            return [.. wanted.Where(batch.Known.ContainsKey).Select(id => batch.Known[id])];
        }

        public Task<DefinitionSummary?> FindAsync(string type, string code, CancellationToken ct = default) => inner.FindAsync(type, code, ct);
    }
}
