using System.Text.Json;
using Catalog.Domain.Checklists;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure.Persistence;

/// <summary>Reads of the current version of a checklist, the one with the highest number.</summary>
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
}
