using BuildingBlocks.Messaging;
using Catalog.Contracts.Objectives;

namespace Catalog.Contracts.Gaps;

/// <summary>The catalog gaps list: every active entry that misses a link, for the whole catalog, by gap and then by code.
/// An inherited link counts, and a link to an inactive entry does not.</summary>
public sealed record ListCatalogGapsQuery : IQuery<IReadOnlyList<CatalogGap>>;

/// <param name="Gap">One of <see cref="CatalogGaps.All"/>.</param>
/// <param name="Segment">The route of the entry's kind under <c>/catalog</c>.</param>
/// <param name="Entry">The entry to open to add the link.</param>
public sealed record CatalogGap(string Gap, string Type, string Segment, EntryName Entry);

/// <summary>The kinds of gap. Also the <c>warnings</c> of a saved entry.</summary>
public static class CatalogGaps
{
    /// <summary>A category or diagnosis that requires no specialization.</summary>
    public const string NoRequiredSpecialization = "NoRequiredSpecialization";

    /// <summary>A diagnosis linked to no discipline.</summary>
    public const string NoDiscipline = "NoDiscipline";

    /// <summary>A diagnosis linked to no skill item.</summary>
    public const string NoSkillItem = "NoSkillItem";

    /// <summary>A skill item no objective is linked to: its weak points show "needs an objective".</summary>
    public const string NoObjective = "NoObjective";

    /// <summary>A discipline with no session form, while the shared default form is not active either. One that was never published
    /// is none.</summary>
    public const string NoSessionForm = "NoSessionForm";

    /// <summary>In the order of the list.</summary>
    public static IReadOnlyList<string> All { get; } = [NoRequiredSpecialization, NoDiscipline, NoSkillItem, NoObjective, NoSessionForm];
}
