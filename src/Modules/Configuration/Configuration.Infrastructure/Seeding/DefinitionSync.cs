using System.Text.Json;
using Configuration.Contracts.Settings;
using Configuration.Domain.Settings;
using Configuration.Infrastructure.Persistence;
using Configuration.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace Configuration.Infrastructure.Seeding;

/// <summary>
/// Copies the declared definitions into <c>setting_definitions</c> on start-up: inserts new keys, updates the
/// rules of existing ones, hides keys no provider declares any more and never deletes values. Idempotent; an
/// unchanged start-up writes nothing. Clears the settings cache, since the rules may have changed.
/// </summary>
internal sealed class DefinitionSync(ConfigurationDbContext db, SettingCatalog catalog, SettingsCache cache, TimeProvider clock)
{
    private static readonly JsonSerializerOptions ConstraintsJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task SyncAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        Dictionary<string, SettingDefinition> stored = await db.Definitions.ToDictionaryAsync(d => d.Key, StringComparer.Ordinal, ct);

        foreach (CatalogEntry entry in catalog.Entries)
        {
            SettingDefinitionSpec spec = entry.Spec;
            if (!stored.Remove(spec.Key, out SettingDefinition? definition))
            {
                definition = SettingDefinition.Create(spec.Key);
                db.Definitions.Add(definition);
            }

            definition.Apply(
                spec.Category.ToString(),
                entry.Module,
                spec.ValueType.ToString(),
                entry.IsRequired ? spec.DefaultValue.GetRawText() : null,
                ConstraintsOf(spec),
                (short)spec.OverridableAt,
                spec.EditableFrom.ToString(),
                spec.IsSensitive,
                entry.DisplayOrder,
                now);
        }

        foreach (SettingDefinition orphan in stored.Values)
        {
            orphan.Hide(now);
        }

        await db.SaveChangesAsync(ct);
        cache.Clear();
    }

    private static string? ConstraintsOf(SettingDefinitionSpec spec) =>
        spec.Min is null && spec.Max is null && spec.AllowedValues is null && spec.MaxLength is null
            ? null
            : JsonSerializer.Serialize(new { min = spec.Min, max = spec.Max, allowedValues = spec.AllowedValues, maxLength = spec.MaxLength }, ConstraintsJson);
}
