using System.Text.Json;
using BuildingBlocks;
using BuildingBlocks.Behaviors;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Outbox;
using Configuration.Contracts.Settings;
using Configuration.Domain;
using Configuration.Domain.Settings;
using Configuration.Infrastructure.Persistence;
using Configuration.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Identity.Contracts.Users;
using Organization.Contracts.Directory;
using SharedKernel;

namespace Configuration.Application.Features.Settings;

/// <summary>The services every settings write needs.</summary>
internal sealed record SettingWriteContext(
    ConfigurationDbContext Db,
    SettingCatalog Catalog,
    SettingsCache Cache,
    IBranchDirectory Branches,
    ICurrentUser CurrentUser,
    IUserDirectory Users,
    AfterCommit AfterCommit,
    TimeProvider Clock);

/// <summary>Where a write lands: the level, and the company and branch it applies to.</summary>
internal readonly record struct WriteTarget(SettingLevel Level, Guid? CompanyId, Guid? BranchId)
{
    public ScopeLevel StoredLevel => (ScopeLevel)(int)Level;

    public Guid? ScopeId => Level switch
    {
        SettingLevel.Global => null,
        SettingLevel.Company => CompanyId,
        _ => BranchId,
    };

    public SettingScope Scope => new(CompanyId, BranchId);
}

/// <summary>
/// Sets or removes one stored value (BR-CFG-002…007), with the rules in order: the key exists, the level allows
/// a value, the level is not below <c>EditableFrom</c>, the value's type and constraints, the dependency rules
/// over the resulting effective values. Every change writes one history row (BR-CFG-008). The caller's permission for the level is checked before (route and
/// scope decorator, plus the handler for company-wide access). Clears the cache after commit and announces
/// <see cref="SettingChanged"/> through the outbox.
/// </summary>
internal static class SettingWrites
{
    public static async Task<Result<SettingRow>> ApplyAsync(
        SettingWriteContext c, string key, WriteTarget target, JsonElement? value, uint? expectedVersion, CancellationToken ct)
    {
        if (c.Catalog.Find(key) is not { } entry)
        {
            return Result.Failure<SettingRow>(ConfigurationErrors.SettingNotFound);
        }

        if (!entry.AllowsAt(target.Level))
        {
            return Result.Failure<SettingRow>(ConfigurationErrors.NotOverridable);
        }

        if (!entry.EditableAt(target.Level))
        {
            return Result.Failure<SettingRow>(ConfigurationErrors.Restricted);
        }

        if (value is { } candidate && SettingValueValidator.Validate(entry, candidate) is { } invalid)
        {
            return Result.Failure<SettingRow>(invalid);
        }

        ScopeLevel level = target.StoredLevel;
        Guid? scopeId = target.ScopeId;
        SettingValue? row = await c.Db.Values.SingleOrDefaultAsync(
            v => v.DefinitionKey == key && v.ScopeLevel == level && v.ScopeId == scopeId, ct);
        if (expectedVersion is { } expected && expected != (row?.Version ?? 0))
        {
            return Result.Failure<SettingRow>(ConcurrencyErrors.Conflict);
        }

        string? json = value?.GetRawText();
        bool unchanged = row is null ? json is null : row.Value == json || json is not null && JsonEquals(row.Value, json);
        if (!unchanged)
        {
            if (await SettingRuleCheck.FindBreakAsync(c, key, target, value, ct) is { } broken)
            {
                return Result.Failure<SettingRow>(broken);
            }

            DateTimeOffset now = c.Clock.GetUtcNow();
            Guid? by = c.CurrentUser.UserId;
            string? byEmail = by is { } userId ? (await c.Users.GetAsync(userId, ct))?.Email : null;
            c.Db.Changes.Add(SettingChange.Record(
                key, entry.Spec.Category.ToString(), level, scopeId, row?.Value, json, entry.Spec.IsSensitive, by, byEmail, now));
            if (json is null)
            {
                c.Db.Values.Remove(row!);
            }
            else if (row is null)
            {
                c.Db.Values.Add(SettingValue.Create(key, level, scopeId, json, by, now));
            }
            else
            {
                row.Set(json, by, now);
            }

            c.Db.Outbox().Enqueue(new SettingChanged(Guid.CreateVersion7(), now, key, target.Level, scopeId));
            await c.Db.SaveChangesAsync(ct);
            c.AfterCommit.Add(() =>
            {
                if (target.Level == SettingLevel.Branch)
                {
                    c.Cache.Remove(key, target.Scope);
                }
                else
                {
                    c.Cache.RemoveKey(key);
                }
            });
        }

        IReadOnlyList<SettingRow> rows = await SettingRows.BuildAsync(
            c.Db, c.Catalog, target.Level, target.CompanyId, target.BranchId, new EditRights(true), ct, key);
        return rows[0];
    }

    /// <summary>The same JSON value written differently (spacing) is not a change.</summary>
    private static bool JsonEquals(string a, string b) => JsonElement.DeepEquals(JsonElement.Parse(a), JsonElement.Parse(b));
}

/// <summary>
/// Evaluates the dependency rules of a changed key over the effective values the change would produce: at the
/// edited scope, and at every scope below it that stores its own value for one of the rule's keys (a company
/// change must not leave a branch override invalid).
/// </summary>
internal static class SettingRuleCheck
{
    public static async Task<Error?> FindBreakAsync(
        SettingWriteContext c, string key, WriteTarget target, JsonElement? value, CancellationToken ct)
    {
        foreach (SettingRule rule in c.Catalog.RulesFor(key))
        {
            List<string> keys = [.. rule.Keys];
            var stored = await c.Db.Values.AsNoTracking()
                .Where(v => keys.Contains(v.DefinitionKey))
                .Select(v => new { v.DefinitionKey, v.ScopeLevel, v.ScopeId, v.Value })
                .ToListAsync(ct);

            // The values after the change.
            List<(string Key, ScopeLevel Level, Guid? ScopeId, JsonElement Value)> after =
                [.. stored
                    .Where(v => !(v.DefinitionKey == key && v.ScopeLevel == target.StoredLevel && v.ScopeId == target.ScopeId))
                    .Select(v => (v.DefinitionKey, v.ScopeLevel, v.ScopeId, JsonElement.Parse(v.Value)))];
            if (value is { } set)
            {
                after.Add((key, target.StoredLevel, target.ScopeId, set));
            }

            foreach (WriteTarget scope in await ScopesToCheckAsync(c, target, after.Select(v => (v.Level, v.ScopeId)), ct))
            {
                var effective = keys.ToDictionary(
                    k => k,
                    k => SettingResolver.Resolve(c.Catalog.Get(k), scope.Level, new StoredValues(
                        Find(after, k, ScopeLevel.Global, null),
                        scope.CompanyId is { } company ? Find(after, k, ScopeLevel.Company, company) : null,
                        scope.BranchId is { } branch ? Find(after, k, ScopeLevel.Branch, branch) : null)).Value,
                    StringComparer.Ordinal);
                if (!rule.Holds(effective))
                {
                    Error error = ConfigurationErrors.Dependency(keys.First(k => k != key), rule.Code);
                    return scope.Level > target.Level && scope.ScopeId is { } below
                        ? error.WithExtension(scope.Level == SettingLevel.Branch ? "branchId" : "companyId", below)
                        : error;
                }
            }
        }

        return null;
    }

    private static async Task<IReadOnlyList<WriteTarget>> ScopesToCheckAsync(
        SettingWriteContext c, WriteTarget target, IEnumerable<(ScopeLevel Level, Guid? ScopeId)> stored, CancellationToken ct)
    {
        List<WriteTarget> scopes = [target];
        List<(ScopeLevel Level, Guid? ScopeId)> below = [.. stored.Where(s => (int)s.Level > (int)target.Level).Distinct()];

        foreach (Guid company in below.Where(s => s.Level == ScopeLevel.Company).Select(s => s.ScopeId!.Value))
        {
            scopes.Add(new WriteTarget(SettingLevel.Company, company, null));
        }

        Guid[] branchIds = [.. below.Where(s => s.Level == ScopeLevel.Branch).Select(s => s.ScopeId!.Value)];
        if (branchIds.Length > 0)
        {
            foreach (BranchSummary branch in await c.Branches.GetManyAsync(branchIds, ct))
            {
                if (target.Level == SettingLevel.Global || branch.CompanyId == target.CompanyId)
                {
                    scopes.Add(new WriteTarget(SettingLevel.Branch, branch.CompanyId, branch.Id));
                }
            }
        }

        return scopes;
    }

    private static JsonElement? Find(
        List<(string Key, ScopeLevel Level, Guid? ScopeId, JsonElement Value)> values, string key, ScopeLevel level, Guid? scopeId)
    {
        foreach ((string k, ScopeLevel l, Guid? s, JsonElement v) in values)
        {
            if (k == key && l == level && s == scopeId)
            {
                return v;
            }
        }

        return null;
    }
}
