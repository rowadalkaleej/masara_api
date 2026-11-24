using System.Collections.Concurrent;
using System.Text.Json;
using Configuration.Contracts.Settings;
using Microsoft.Extensions.Caching.Memory;

namespace Configuration.Infrastructure.Settings;

/// <summary>
/// Effective values per (key, scope), for 30 seconds (decision D4). The writing instance clears what it changed
/// after commit: a branch value clears one entry, a company or global value the whole key. Other instances
/// catch up when their entries expire. Clearing bumps a generation that is part of the cache key, so it needs
/// no enumeration of entries.
/// </summary>
internal sealed class SettingsCache(IMemoryCache cache)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, long> keyGenerations = new(StringComparer.Ordinal);
    private long generation;

    public bool TryGet(string key, SettingScope scope, out JsonElement value) =>
        cache.TryGetValue(CacheKey(key, scope), out value);

    public void Set(string key, SettingScope scope, JsonElement value) =>
        cache.Set(CacheKey(key, scope), value, Lifetime);

    /// <summary>A branch value changed: only that branch's entry.</summary>
    public void Remove(string key, SettingScope scope) => cache.Remove(CacheKey(key, scope));

    /// <summary>A global or company value changed: every scope of the key.</summary>
    public void RemoveKey(string key) => keyGenerations.AddOrUpdate(key, 1, static (_, g) => g + 1);

    /// <summary>Definitions were synced (start-up, or a test reset): drop everything.</summary>
    public void Clear() => Interlocked.Increment(ref generation);

    private string CacheKey(string key, SettingScope scope) =>
        $"cfg:{Interlocked.Read(ref generation)}:{keyGenerations.GetValueOrDefault(key)}:{key}:{scope.CompanyId}:{scope.BranchId}";
}
