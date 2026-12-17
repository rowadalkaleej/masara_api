using BuildingBlocks.Definitions;
using Diagnosis.Contracts;
using Diagnosis.Contracts.Definitions;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Diagnosis.Application.Features;

/// <summary>
/// What uses a category or a diagnosis (C4): this module's own rows (sub-categories, diagnoses) and what every other
/// module reports through <see cref="IDefinitionUsageProvider"/> (Education: teachers, groups, programmes). Only kinds
/// with a count above zero are returned.
/// </summary>
internal sealed class DefinitionUsage(DiagnosisDbContext db, IEnumerable<IDefinitionUsageProvider> providers)
{
    public const string SubcategoriesKind = "diagnosis.subcategories";
    public const string DiagnosesKind = "diagnosis.diagnoses";

    public async Task<IReadOnlyList<UsageItem>> OfCategoryAsync(Guid id, CancellationToken ct)
    {
        List<UsageItem> usage =
        [
            new(SubcategoriesKind, await db.Categories.CountAsync(c => c.ParentId == id, ct)),
            new(DiagnosesKind, await db.Diagnoses.CountAsync(d => d.CategoryId == id, ct)),
        ];
        usage.AddRange(await OthersAsync(id, DiagnosisDefinitions.Category, ct));
        return [.. usage.Where(u => u.Count > 0)];
    }

    public async Task<IReadOnlyList<UsageItem>> OfDiagnosisAsync(Guid id, CancellationToken ct) =>
        [.. (await OthersAsync(id, DiagnosisDefinitions.Diagnosis, ct)).Where(u => u.Count > 0)];

    private async Task<List<UsageItem>> OthersAsync(Guid id, string type, CancellationToken ct)
    {
        List<UsageItem> usage = [];
        foreach (IDefinitionUsageProvider provider in providers)
        {
            usage.AddRange((await provider.CountAsync(id, type, ct)).Select(u => new UsageItem(u.Kind, u.Count)));
        }

        // Several providers may report the same kind: one line per kind.
        return [.. usage.GroupBy(u => u.Kind).Select(g => new UsageItem(g.Key, g.Sum(u => u.Count)))];
    }
}
