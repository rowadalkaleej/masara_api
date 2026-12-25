using System.Text.Json;
using Catalog.Domain.Checklists;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure.Persistence;

/// <summary>Reads of the versions of checklists. The current one of a checklist has the highest number.</summary>
internal static class ChecklistVersions
{
    public static IQueryable<ChecklistVersion> CurrentChecklistVersions(this CatalogDbContext db) =>
        db.ChecklistVersions.Where(v => !db.ChecklistVersions.Any(n => n.ChecklistId == v.ChecklistId && n.Number > v.Number));

    /// <summary>Of every checklist that has the skill item now.</summary>
    public static IQueryable<ChecklistVersion> CurrentChecklistVersionsWith(this CatalogDbContext db, Guid skillItemId)
    {
        string item = JsonSerializer.Serialize(new[] { new { skillItem = skillItemId } });
        return db.CurrentChecklistVersions().Where(v => EF.Functions.JsonContains(v.Items, item));
    }

    /// <summary>How many checklists have the skill item or the objective in any version, an older one included: a diagnosis
    /// may have used that one, and it can still be read.</summary>
    public static Task<int> CountChecklistsEverWithAsync(this CatalogDbContext db, Guid id, CancellationToken ct)
    {
        string skillItem = JsonSerializer.Serialize(new[] { new { skillItem = id } });
        string objective = JsonSerializer.Serialize(new[] { new { objective = id } });
        return db.ChecklistVersions
            .Where(v => EF.Functions.JsonContains(v.Items, skillItem) || EF.Functions.JsonContains(v.Items, objective))
            .Select(v => v.ChecklistId).Distinct().CountAsync(ct);
    }
}
