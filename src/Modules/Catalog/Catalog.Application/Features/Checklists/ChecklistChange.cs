using System.Text.Json;
using BuildingBlocks.Definitions;
using Catalog.Contracts.Checklists;
using A = Catalog.Contracts.CatalogAttributes;

namespace Catalog.Application.Features.Checklists;

/// <summary>What the items of a checklist take from it.</summary>
/// <param name="Moved">It changed its discipline, and its items go with it.</param>
/// <param name="HasNewRule">It changed its mastery rule, and the objectives of its items follow.</param>
/// <param name="Reworded">It changed its name or its description.</param>
internal sealed record ChecklistChange(Guid ChecklistId, Guid Discipline, ChecklistMasteryRule Rule, bool Moved, bool HasNewRule, bool Reworded)
{
    /// <param name="before">Null for a new checklist.</param>
    public static ChecklistChange Of(DefinitionDetails now, DefinitionDetails? before)
    {
        (Guid discipline, ChecklistMasteryRule rule) = Read(now);
        (Guid Discipline, ChecklistMasteryRule Rule) old = before is null ? (discipline, rule) : Read(before);
        return new ChecklistChange(now.Id, discipline, rule, discipline != old.Discipline, rule != old.Rule, before is not null && Words(now) != Words(before));
    }

    private static (string, string, string?, string?) Words(DefinitionDetails d) => (d.NameAr, d.NameEn, d.DescriptionAr, d.DescriptionEn);

    private static (Guid Discipline, ChecklistMasteryRule Rule) Read(DefinitionDetails checklist) =>
        (checklist.Attributes.GetProperty(A.Discipline).Deserialize<Guid>(),
            checklist.Attributes.GetProperty(A.MasteryRule).Deserialize<ChecklistMasteryRule>(JsonSerializerOptions.Web)!);
}
