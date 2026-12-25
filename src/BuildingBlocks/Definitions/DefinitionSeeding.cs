using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;

namespace BuildingBlocks.Definitions;

/// <summary>Remembers that the starter seed created a definition (decision D9), so a definition an administrator
/// deleted is never created again.</summary>
public sealed class DefinitionSeedMarker
{
    private DefinitionSeedMarker()
    {
    }

    public string Type { get; private set; } = string.Empty;
    public string Code { get; private set; } = string.Empty;
    public DateTimeOffset SeededAt { get; private set; }

    public static DefinitionSeedMarker Create(string type, string code, DateTimeOffset now) =>
        new() { Type = type, Code = code, SeededAt = now };
}

/// <summary>One starter definition. <see cref="Parent"/> is the parent's code (of <see cref="ParentType"/>, or the
/// same type); <see cref="Links"/> name target codes per link set, as <c>type:code</c>.</summary>
public sealed record SeedDefinition(string Type, string Code, string NameAr, string NameEn)
{
    public string? DescriptionAr { get; init; }
    public string? DescriptionEn { get; init; }
    public string? Parent { get; init; }
    public string? ParentType { get; init; }
    public JsonObject? Attributes { get; init; }
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? Links { get; init; }

    /// <summary>It is not created when none of the definitions its <see cref="Links"/> name exists: without them it is of no
    /// use.</summary>
    public bool RequiresLinks { get; init; }

    /// <summary>False creates it inactive. Read by <see cref="DefinitionSeeder"/> only.</summary>
    public bool IsActive { get; init; } = true;
}

/// <summary>
/// Writes the starter definitions once, in order, as unreviewed definitions (D9): an existing code is left exactly
/// as the administrators keep it, and a code seeded before is never created again. Reference attributes may name
/// another seeded definition as <c>@type:code</c>, or give the id of a definition of another module.
/// </summary>
public static class DefinitionSeeder
{
    public static async Task<int> SeedAsync<TContext>(
        TContext db, DefinitionTypeRegistry registry, IEnumerable<SeedDefinition> items, DateTimeOffset now, CancellationToken ct)
        where TContext : DbContext
    {
        DbSet<ReferenceDefinition> definitions = db.Set<ReferenceDefinition>();
        DbSet<DefinitionSeedMarker> markers = db.Set<DefinitionSeedMarker>();
        HashSet<(string, string)> seeded = [.. (await markers.AsNoTracking().ToListAsync(ct)).Select(m => (m.Type, m.Code))];
        Dictionary<(string, string), Guid> ids = (await definitions.AsNoTracking()
                .Select(d => new { d.Type, d.Code, d.Id }).ToListAsync(ct))
            .ToDictionary(d => (d.Type, d.Code), d => d.Id);
        Dictionary<(string, Guid?), int> sequences = [];
        int created = 0;

        foreach (SeedDefinition item in items)
        {
            if (seeded.Contains((item.Type, item.Code)) || ids.ContainsKey((item.Type, item.Code)))
            {
                continue;
            }

            DefinitionTypeSpec spec = registry.Get(item.Type);
            Guid? parentId = item.Parent is { } p && ids.TryGetValue((item.ParentType ?? item.Type, p), out Guid pid) ? pid : null;
            if (item.Parent is not null && parentId is null)
            {
                continue;
            }

            if (item.RequiresLinks && item.Links?.Any(l => l.Value.Any(code => ids.ContainsKey((spec.Link(l.Key)!.TargetType, code)))) != true)
            {
                continue;
            }

            if (!sequences.TryGetValue((item.Type, parentId), out int sequence))
            {
                sequence = await definitions.Where(d => d.Type == item.Type && d.ParentId == parentId)
                    .MaxAsync(d => (int?)d.Sequence, ct) ?? 0;
            }

            sequences[(item.Type, parentId)] = ++sequence;
            var id = Guid.CreateVersion7();
            var definition = ReferenceDefinition.CreateWithId(id, item.Type, item.Code, parentId, sequence, now, null);
            JsonObject attributes = item.Attributes?.DeepClone().AsObject() ?? [];
            foreach (AttributeSpec reference in spec.Attributes.Where(a => a.Kind == AttributeKind.Reference))
            {
                if (attributes[reference.Name]?.GetValue<string>() is { } value && value.StartsWith('@'))
                {
                    string[] parts = value[1..].Split(':', 2);
                    if (ids.TryGetValue((parts[0], parts[1]), out Guid target))
                    {
                        attributes[reference.Name] = target.ToString();
                        db.Add(DefinitionLink.Create(id, item.Type, DefinitionLinks.AttributePrefix + reference.Name, target, parts[0]));
                    }
                    else
                    {
                        attributes.Remove(reference.Name);
                    }
                }
                else if (Guid.TryParse(attributes[reference.Name]?.GetValue<string>(), out Guid other))
                {
                    db.Add(DefinitionLink.Create(id, item.Type, DefinitionLinks.AttributePrefix + reference.Name, other, reference.TargetType!));
                }
            }

            JsonObject mirror = [];
            foreach ((string name, IReadOnlyList<string> targets) in item.Links ?? new Dictionary<string, IReadOnlyList<string>>())
            {
                LinkSpec link = spec.Link(name)!;
                List<Guid> targetIds = [.. targets.Select(t => ids.TryGetValue((link.TargetType, t), out Guid g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Order()];
                foreach (Guid target in targetIds)
                {
                    db.Add(DefinitionLink.Create(id, item.Type, name, target, link.TargetType));
                }

                mirror[name] = new JsonArray([.. targetIds.Select(g => (JsonNode)JsonValue.Create(g.ToString()))]);
            }

            definition.SetContent(item.NameAr, item.NameEn, item.DescriptionAr, item.DescriptionEn, DefinitionAttributes.Serialize(attributes));
            definition.SetLinks(mirror.ToJsonString());
            definition.SetStatus(item.IsActive ? DefinitionStatus.Active : DefinitionStatus.Inactive);
            definitions.Add(definition);
            if (spec.Revisioned)
            {
                db.Add(DefinitionRevision.Create(id, 1, new JsonObject
                {
                    ["code"] = definition.Code, ["nameAr"] = definition.NameAr, ["nameEn"] = definition.NameEn,
                    ["descriptionAr"] = definition.DescriptionAr, ["descriptionEn"] = definition.DescriptionEn,
                    ["parentId"] = parentId?.ToString(), ["attributes"] = attributes.DeepClone(), ["links"] = mirror.DeepClone(),
                }.ToJsonString(), "Starter seed", now, null));
            }

            markers.Add(DefinitionSeedMarker.Create(item.Type, item.Code, now));
            ids[(item.Type, item.Code)] = id;
            created++;
        }

        await db.SaveChangesAsync(ct);
        return created;
    }
}
