using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.Checklists;
using Catalog.Domain.Checklists;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Application.Features.Checklists;

internal sealed class ChecklistDirectory(CatalogDbContext db) : IChecklistDirectory
{
    public async Task<IReadOnlyList<CurrentChecklist>> GetActiveAsync(Guid disciplineId, Guid? checklistId = null, CancellationToken ct = default)
    {
        string ofDiscipline = new JsonObject { [CatalogAttributes.Discipline] = disciplineId.ToString() }.ToJsonString();
        var checklists = await db.Definitions.AsNoTracking()
            .Where(d => d.Type == CatalogDefinitions.Checklist && d.Status == DefinitionStatus.Active && EF.Functions.JsonContains(d.Attributes, ofDiscipline)
                && (checklistId == null || d.Id == checklistId))
            .OrderBy(d => d.Code).Select(d => new { d.Id, d.NameAr, d.NameEn }).ToListAsync(ct);
        Guid[] ids = [.. checklists.Select(c => c.Id)];
        Dictionary<Guid, ChecklistVersion> current = await db.CurrentChecklistVersions().AsNoTracking()
            .Where(v => ids.Contains(v.ChecklistId)).ToDictionaryAsync(v => v.ChecklistId, ct);
        return
        [
            .. checklists.Select(c => new CurrentChecklist(c.Id, c.NameAr, c.NameEn, current[c.Id].Number, ChecklistReads.ItemsOf(current[c.Id]).Count)),
        ];
    }

    /// <summary>One query for all the versions that are frozen. Only the current version of a checklist can still be open.</summary>
    public async Task<IReadOnlyList<ChecklistVersionDetails>> GetVersionsAsync(IReadOnlyDictionary<Guid, int> numbers, CancellationToken ct = default)
    {
        Guid[] ids = [.. numbers.Keys];
        int[] asked = [.. numbers.Values.Distinct()];
        var versions = await db.ChecklistVersions.AsNoTracking().Where(v => ids.Contains(v.ChecklistId) && asked.Contains(v.Number))
            .Select(v => new { Version = v, IsCurrent = !db.ChecklistVersions.Any(n => n.ChecklistId == v.ChecklistId && n.Number > v.Number) }).ToListAsync(ct);
        List<ChecklistVersionDetails> found = [];
        foreach (var row in versions.Where(v => numbers[v.Version.ChecklistId] == v.Version.Number))
        {
            ChecklistVersion version = row.Version;
            ChecklistSnapshot content = await ChecklistReads.SnapshotAsync(db, version, ct);
            found.Add(new ChecklistVersionDetails(
                version.ChecklistId, version.Number, row.IsCurrent, version.UsedAt is not null, version.CreatedAt,
                content.NameAr, content.NameEn, content.DescriptionAr, content.DescriptionEn, content.Discipline, content.MasteryRule,
                ChecklistReads.Sections(content.Items)));
        }

        return found;
    }
}
