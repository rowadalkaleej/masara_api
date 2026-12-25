using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.Checklists;
using Catalog.Contracts.Objectives;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using A = Catalog.Contracts.CatalogAttributes;
using Columns = Catalog.Contracts.Checklists.ChecklistFileColumns;

namespace Catalog.Application.Features.Checklists.Loading;

/// <summary>
/// The rows of one skill area with the same Arabic goal are about one goal, so they get one text. Its English is the one the
/// file gives, else the one of that goal in the catalog, else the Arabic. Two English texts for one Arabic goal are an error:
/// they would make two goals.
/// </summary>
internal static class ChecklistFileGoals
{
    private const string AreaLink = DefinitionLinks.AttributePrefix + A.SkillArea;

    public static async Task<ChecklistFileRow[]> CompleteAsync(CatalogDbContext db, ChecklistFileRow[] rows, ChecklistFileProblems problems, CancellationToken ct)
    {
        Guid[] areas = [.. rows.Select(r => r.SkillArea?.Id).OfType<Guid>().Distinct()];
        var stored = await (
            from goal in db.Definitions
            join link in db.DefinitionLinks on goal.Id equals link.SourceId
            where goal.Type == CatalogDefinitions.Goal && goal.Status == DefinitionStatus.Active && link.Name == AreaLink && areas.Contains(link.TargetId)
            orderby goal.Code
            select new { SkillArea = link.TargetId, goal.NameAr, goal.NameEn }).ToListAsync(ct);
        ILookup<(Guid?, string), LocalizedText> inCatalog = stored.ToLookup(g => ((Guid?)g.SkillArea, FileText.Key(g.NameAr)), g => new LocalizedText(g.NameAr, g.NameEn));

        var complete = (ChecklistFileRow[])rows.Clone();
        foreach (IGrouping<(Guid?, string), (int, ChecklistFileRow Row)> same in rows.Index()
            .Where(r => r.Item.Goal?.Ar is not null).GroupBy(r => (r.Item.SkillArea?.Id, FileText.Key(r.Item.Goal!.Ar!))))
        {
            string? english = same.Select(r => r.Row.Goal!.En).FirstOrDefault(en => en is not null);
            LocalizedText? known = inCatalog[same.Key].FirstOrDefault(g => english is null || FileText.Key(g.En!) == FileText.Key(english));
            LocalizedText text = known ?? new LocalizedText(same.First().Row.Goal!.Ar, english ?? same.First().Row.Goal!.Ar);
            foreach ((int i, ChecklistFileRow row) in same)
            {
                if (row.Goal!.En is { } given && FileText.Key(given) != FileText.Key(english!))
                {
                    problems.ErrorOnce(row.Row, Columns.GoalEn, "catalog.checklist_file.goal_english_differs", "A row above gives this goal another English text.");
                }
                else if (known is null && english is null)
                {
                    problems.EnglishMissing(row.Row, Columns.GoalEn);
                }

                complete[i] = row with { Goal = text };
            }
        }

        return complete;
    }
}
