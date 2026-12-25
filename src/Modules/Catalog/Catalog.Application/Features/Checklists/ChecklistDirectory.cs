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
    public async Task<IReadOnlyList<CurrentChecklist>> GetActiveAsync(Guid disciplineId, CancellationToken ct = default)
    {
        string ofDiscipline = new JsonObject { [CatalogAttributes.Discipline] = disciplineId.ToString() }.ToJsonString();
        var checklists = await db.Definitions.AsNoTracking()
            .Where(d => d.Type == CatalogDefinitions.Checklist && d.Status == DefinitionStatus.Active && EF.Functions.JsonContains(d.Attributes, ofDiscipline))
            .OrderBy(d => d.Code).Select(d => new { d.Id, d.NameAr, d.NameEn }).ToListAsync(ct);
        Guid[] ids = [.. checklists.Select(c => c.Id)];
        Dictionary<Guid, ChecklistVersion> current = await db.CurrentChecklistVersions().AsNoTracking()
            .Where(v => ids.Contains(v.ChecklistId)).ToDictionaryAsync(v => v.ChecklistId, ct);
        return
        [
            .. checklists.Select(c => new CurrentChecklist(c.Id, c.NameAr, c.NameEn, current[c.Id].Number, ChecklistReads.ItemsOf(current[c.Id]).Count)),
        ];
    }
}
