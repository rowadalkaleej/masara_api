using System.Text.Json.Nodes;
using SharedKernel;

namespace BuildingBlocks.Definitions;

/// <summary>
/// Reads definitions of any module by id (decision: no cross-schema foreign keys; references are checked here). A
/// composite over every module's <see cref="IDefinitionSource"/>.
/// </summary>
public interface IDefinitionDirectory
{
    Task<IReadOnlyList<DefinitionSummary>> GetManyAsync(IEnumerable<Guid> ids, CancellationToken ct = default);

    async Task<DefinitionSummary?> GetAsync(Guid id, CancellationToken ct = default) =>
        await GetManyAsync([id], ct) is [var first, ..] ? first : null;

    /// <summary>The definition of <paramref name="type"/> with this code, for a seed that names one of another module.</summary>
    Task<DefinitionSummary?> FindAsync(string type, string code, CancellationToken ct = default);
}

/// <summary>One module's definitions, for <see cref="IDefinitionDirectory"/>.</summary>
public interface IDefinitionSource
{
    /// <summary>The module prefix of the type keys it holds (<c>catalog</c>).</summary>
    string Module { get; }

    Task<IReadOnlyList<DefinitionSummary>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    Task<DefinitionSummary?> FindAsync(string type, string code, CancellationToken ct = default);
}

internal sealed class CompositeDefinitionDirectory(IEnumerable<IDefinitionSource> sources) : IDefinitionDirectory
{
    public async Task<IReadOnlyList<DefinitionSummary>> GetManyAsync(IEnumerable<Guid> ids, CancellationToken ct = default)
    {
        Guid[] wanted = [.. ids.Distinct()];
        if (wanted.Length == 0)
        {
            return [];
        }

        List<DefinitionSummary> found = [];
        foreach (IDefinitionSource source in sources)
        {
            Guid[] missing = [.. wanted.Except(found.Select(f => f.Id))];
            if (missing.Length == 0)
            {
                break;
            }

            found.AddRange(await source.GetManyAsync(missing, ct));
        }

        return found;
    }

    public async Task<DefinitionSummary?> FindAsync(string type, string code, CancellationToken ct = default) =>
        sources.FirstOrDefault(s => type.StartsWith($"{s.Module}.", StringComparison.Ordinal)) is { } source
            ? await source.FindAsync(type, code, ct)
            : null;
}

/// <summary>
/// Reports what refers to a definition (FR-DEF-04, FR-DEF-07). Every module registers one for its own tables; the
/// engine asks all of them, so a domain used by an Education program cannot be deleted from Catalog.
/// </summary>
public interface IDefinitionUsageProvider
{
    Task<IReadOnlyList<UsageCount>> CountAsync(Guid definitionId, string type, CancellationToken ct = default);
}

/// <summary>
/// A type's own cross-field rule (a scale's levels, a measurement method's scale, a skill's prerequisites). Runs after
/// the common checks, with the normalized attributes. Returns field errors (400) or a business error.
/// </summary>
public interface IDefinitionRule
{
    /// <summary>The type key the rule applies to.</summary>
    string Type { get; }

    /// <summary>Whether the definition may be saved like this. It may complete the attributes of the definition itself, and
    /// changes nothing else: another check can still refuse the change.</summary>
    Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default);

    /// <summary>What the change brings with it elsewhere (a neighbour that moves along). Called once every check has passed,
    /// and saved with the definition.</summary>
    Task ApplyAsync(DefinitionRuleContext context, CancellationToken ct = default) => Task.CompletedTask;

    /// <summary>Whether the definition may be activated or deactivated, asked only when its state would change. Null: it
    /// may.</summary>
    Task<Error?> CheckStatusAsync(ReferenceDefinition definition, bool active, CancellationToken ct = default) => Task.FromResult<Error?>(null);

    /// <summary>Whether the definition may be deleted once nothing uses it. Null: it may.</summary>
    Error? CheckDelete(ReferenceDefinition definition) => null;

    /// <summary>Removes what the module keeps of a definition outside it. Called once every check has passed, and saved with
    /// the delete.</summary>
    Task ApplyDeleteAsync(ReferenceDefinition definition, CancellationToken ct = default) => Task.CompletedTask;
}

/// <summary>What is missing on a saved definition without stopping it from being used: a link it should have. Returned with
/// the definition, after every save and on every read.</summary>
public interface IDefinitionWarnings
{
    /// <summary>The names of the gaps the screens translate. Empty for a type the module has no warning for.</summary>
    Task<IReadOnlyList<string>> FindAsync(Guid definitionId, string type, CancellationToken ct = default);
}

/// <summary>What a rule sees. <see cref="Existing"/> is null on create. <see cref="Links"/> holds the link sets after
/// the change (target ids).</summary>
public sealed record DefinitionRuleContext(
    DefinitionTypeSpec Spec,
    ReferenceDefinition? Existing,
    Guid Id,
    Guid? ParentId,
    JsonObject Attributes,
    IReadOnlyDictionary<string, IReadOnlyList<Guid>> Links,
    IDefinitionDirectory Directory);

public sealed record DefinitionRuleResult(IReadOnlyList<FieldError> FieldErrors, Error? Error = null)
{
    public static readonly DefinitionRuleResult Ok = new([]);

    public static DefinitionRuleResult Field(string field, string code, string detail) => new([new FieldError(field, code, detail)]);

    public static DefinitionRuleResult Fail(Error error) => new([], error);
}

/// <summary>Resolves user display names (reviewer, revision author) without the kit depending on Identity. Each host
/// registers one; the default answers nothing.</summary>
public interface IUserNameLookup
{
    Task<IReadOnlyDictionary<Guid, UserDisplayName>> GetNamesAsync(IEnumerable<Guid> userIds, CancellationToken ct = default);
}

/// <param name="NameEn">The English name, when the user has one.</param>
public sealed record UserDisplayName(string Name, string? NameEn);

internal sealed class NoUserNames : IUserNameLookup
{
    public Task<IReadOnlyDictionary<Guid, UserDisplayName>> GetNamesAsync(IEnumerable<Guid> userIds, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyDictionary<Guid, UserDisplayName>>(new Dictionary<Guid, UserDisplayName>());
}
