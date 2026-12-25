using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace BuildingBlocks.Definitions;

/// <summary>
/// Definitions that are written together. New ones are saved at once, by the caller; a change of a saved one is saved with
/// everything before it. Many of them ask about the same few parents and references: the batch remembers the answers, and
/// forgets the ones a change may have made wrong. Every check still runs for every definition, against the saved ones and
/// against those of the batch.
/// </summary>
/// <param name="origin">Where the content of all of them comes from.</param>
public sealed class DefinitionBatch(DefinitionOrigin origin)
{
    private readonly HashSet<(string Type, Guid? ParentId, string Language, string Name)> newNames = [];

    internal DefinitionOrigin Origin { get; } = origin;

    /// <summary>What is wrong with a parent, for a definition of a type that is put under it.</summary>
    internal Dictionary<(string Type, Guid? ParentId), IReadOnlyList<FieldError>> ParentErrors { get; } = [];

    internal Dictionary<(string Type, Guid? ParentId), int> LastSequences { get; } = [];

    internal Dictionary<Guid, DefinitionSummary> Known { get; } = [];

    /// <summary>Every code of a type, saved or in the batch. A code never changes.</summary>
    internal Dictionary<string, HashSet<string>> Codes { get; } = new(StringComparer.Ordinal);

    /// <summary>Whether it has definitions the database may not know yet.</summary>
    internal bool HasNew => newNames.Count > 0;

    internal bool HasName(string type, Guid? parentId, string nameAr, string nameEn) =>
        newNames.Contains((type, parentId, "ar", nameAr.ToUpperInvariant())) || newNames.Contains((type, parentId, "en", nameEn.ToUpperInvariant()));

    internal void Added(ReferenceDefinition definition)
    {
        Codes[definition.Type].Add(definition.Code);
        newNames.Add((definition.Type, definition.ParentId, "ar", definition.NameAr.ToUpperInvariant()));
        newNames.Add((definition.Type, definition.ParentId, "en", definition.NameEn.ToUpperInvariant()));
        LastSequences[(definition.Type, definition.ParentId)] = definition.Sequence;
        Known[definition.Id] = definition.ToSummary(true);
    }

    /// <summary>The database has the names now, and is asked about them.</summary>
    internal void Saved() => newNames.Clear();

    /// <param name="formerParent">Where it was before the change.</param>
    /// <param name="hasChildren">Whether others can be under it: what is active below it may have changed with it.</param>
    internal void Changed(ReferenceDefinition definition, Guid? formerParent, bool hasChildren)
    {
        Known.Remove(definition.Id);
        if (formerParent != definition.ParentId)
        {
            LastSequences.Remove((definition.Type, formerParent));
            LastSequences.Remove((definition.Type, definition.ParentId));
        }

        if (hasChildren)
        {
            ParentErrors.Clear();
            Known.Clear();
        }
    }

    /// <summary>The directory, asked once for each definition. What it finds in <paramref name="db"/> is not deleted before
    /// the batch is saved.</summary>
    internal sealed class Directory(DefinitionBatch batch, IDefinitionDirectory inner, DbContext db) : IDefinitionDirectory
    {
        public async Task<IReadOnlyList<DefinitionSummary>> GetManyAsync(IEnumerable<Guid> ids, CancellationToken ct = default)
        {
            Guid[] wanted = [.. ids.Distinct()];
            Guid[] unknown = [.. wanted.Where(id => !batch.Known.ContainsKey(id))];
            await db.KeepDefinitionsAsync(unknown, ct);
            foreach (DefinitionSummary found in await inner.GetManyAsync(unknown, ct))
            {
                batch.Known[found.Id] = found;
            }

            return [.. wanted.Where(batch.Known.ContainsKey).Select(id => batch.Known[id])];
        }

        public Task<DefinitionSummary?> FindAsync(string type, string code, CancellationToken ct = default) => inner.FindAsync(type, code, ct);
    }
}
