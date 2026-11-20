using System.Text.Json;
using Configuration.Contracts.Settings;
using Configuration.Domain.Settings;
using Configuration.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Configuration.Infrastructure.Settings;

/// <summary>
/// Resolves effective values from stored Global, Company and Branch values (BR-CFG-005), cached per (key,
/// scope) for <see cref="SettingsCache.Lifetime"/>. Uncached keys are read in one query by the unique index.
/// </summary>
internal sealed class StoredSettingsReader(ConfigurationDbContext db, SettingCatalog catalog, SettingsCache cache) : ISettingsReader
{
    public async Task<T> GetEffectiveAsync<T>(string key, SettingScope scope, CancellationToken ct = default)
    {
        IReadOnlyDictionary<string, JsonElement> values = await GetManyEffectiveAsync([key], scope, ct);
        return values[key].Deserialize<T>()!;
    }

    public async Task<IReadOnlyDictionary<string, JsonElement>> GetManyEffectiveAsync(
        IEnumerable<string> keys, SettingScope scope, CancellationToken ct = default)
    {
        scope = Normalize(scope);
        Dictionary<string, JsonElement> result = new(StringComparer.Ordinal);
        List<CatalogEntry> missing = [];
        foreach (string key in keys.Distinct(StringComparer.Ordinal))
        {
            CatalogEntry entry = catalog.Get(key);
            if (cache.TryGet(key, scope, out JsonElement cached))
            {
                result[key] = cached;
            }
            else
            {
                missing.Add(entry);
            }
        }

        if (missing.Count == 0)
        {
            return result;
        }

        SettingLevel viewed = scope.BranchId is not null ? SettingLevel.Branch
            : scope.CompanyId is not null ? SettingLevel.Company : SettingLevel.Global;
        Dictionary<string, StoredValues> stored = await StoredValuesQuery.LoadAsync(
            db, [.. missing.Select(static e => e.Spec.Key)], scope.CompanyId, scope.BranchId, ct);

        foreach (CatalogEntry entry in missing)
        {
            JsonElement value = SettingResolver.Resolve(entry, viewed, stored.GetValueOrDefault(entry.Spec.Key)).Value;
            cache.Set(entry.Spec.Key, scope, value);
            result[entry.Spec.Key] = value;
        }

        return result;
    }

    /// <summary>A branch without a company resolves like the company-less scope: Global.</summary>
    private static SettingScope Normalize(SettingScope scope) =>
        scope.CompanyId is null || scope.CompanyId == Guid.Empty ? SettingScope.Global
            : scope.BranchId == Guid.Empty ? scope with { BranchId = null } : scope;
}

/// <summary>Reads the stored values of some keys at Global, one company and (optionally) one branch.</summary>
internal static class StoredValuesQuery
{
    public static async Task<Dictionary<string, StoredValues>> LoadAsync(
        ConfigurationDbContext db, IReadOnlyCollection<string>? keys, Guid? companyId, Guid? branchId, CancellationToken ct)
    {
        IQueryable<SettingValue> query = db.Values.AsNoTracking().Where(v =>
            v.ScopeLevel == ScopeLevel.Global
            || companyId != null && v.ScopeLevel == ScopeLevel.Company && v.ScopeId == companyId
            || branchId != null && v.ScopeLevel == ScopeLevel.Branch && v.ScopeId == branchId);
        if (keys is not null)
        {
            query = query.Where(v => keys.Contains(v.DefinitionKey));
        }

        var rows = await query.Select(v => new { v.DefinitionKey, v.ScopeLevel, v.Value, v.Version }).ToListAsync(ct);
        return rows.GroupBy(r => r.DefinitionKey, StringComparer.Ordinal).ToDictionary(
            g => g.Key,
            g =>
            {
                var global = g.FirstOrDefault(r => r.ScopeLevel == ScopeLevel.Global);
                var company = g.FirstOrDefault(r => r.ScopeLevel == ScopeLevel.Company);
                var branch = g.FirstOrDefault(r => r.ScopeLevel == ScopeLevel.Branch);
                return new StoredValues(
                    Parse(global?.Value), Parse(company?.Value), Parse(branch?.Value),
                    global?.Version ?? 0, company?.Version ?? 0, branch?.Version ?? 0);
            },
            StringComparer.Ordinal);
    }

    private static JsonElement? Parse(string? json) => json is null ? null : JsonElement.Parse(json);
}
