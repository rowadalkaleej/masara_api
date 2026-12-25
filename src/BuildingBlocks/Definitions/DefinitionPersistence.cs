using BuildingBlocks.Auditing;
using Microsoft.EntityFrameworkCore;

namespace BuildingBlocks.Definitions;

/// <summary>Maps the three definition tables into a module's schema: <c>definitions</c>, <c>definition_links</c>
/// and <c>definition_revisions</c>.</summary>
public static class DefinitionModelConfiguration
{
    public static ModelBuilder ConfigureDefinitions(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ReferenceDefinition>(b =>
        {
            b.ToTable("definitions", t =>
            {
                t.HasCheckConstraint("ck_definitions_code", "\"Code\" ~ '^[A-Z0-9_-]{2,30}$'");
                t.HasCheckConstraint("ck_definitions_status", "\"Status\" IN (0, 1)");
            });
            b.HasKey(d => d.Id);
            b.Property(d => d.Id).ValueGeneratedNever();
            b.Property(d => d.Type).HasMaxLength(60).IsRequired();
            b.Property(d => d.Code).HasMaxLength(ReferenceDefinition.CodeMaxLength).IsRequired();
            b.Property(d => d.NameAr).HasMaxLength(ReferenceDefinition.NameMaxLength).IsRequired();
            b.Property(d => d.NameEn).HasMaxLength(ReferenceDefinition.NameMaxLength).IsRequired();
            b.Property(d => d.DescriptionAr).HasMaxLength(ReferenceDefinition.DescriptionMaxLength);
            b.Property(d => d.DescriptionEn).HasMaxLength(ReferenceDefinition.DescriptionMaxLength);
            b.Property(d => d.Status).HasConversion<short>();
            b.Property(d => d.Attributes).HasColumnType("jsonb").IsRequired();
            b.Property(d => d.Links).HasColumnType("jsonb").IsRequired();
            b.Property(d => d.Version).IsRowVersion().IsNotAudited();
            b.HasIndex(d => new { d.Type, d.Code }).IsUnique().HasDatabaseName("ux_definitions_code");
            b.HasIndex(d => new { d.Type, d.ParentId, d.Sequence }).HasDatabaseName("ix_definitions_parent");
            b.HasIndex(d => d.ParentId).HasDatabaseName("ix_definitions_parent_id");
            b.HasIndex(d => d.Attributes).HasMethod("gin").HasDatabaseName("ix_definitions_attributes");
            b.HasOne<ReferenceDefinition>().WithMany().HasForeignKey(d => d.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DefinitionLink>(b =>
        {
            b.ToTable("definition_links");
            b.HasKey(l => new { l.SourceId, l.Name, l.TargetId });
            b.Property(l => l.SourceType).HasMaxLength(60).IsRequired();
            b.Property(l => l.Name).HasMaxLength(60).IsRequired();
            b.Property(l => l.TargetType).HasMaxLength(60).IsRequired();
            b.Property(l => l.Number).UseIdentityByDefaultColumn();
            b.HasIndex(l => l.TargetId).HasDatabaseName("ix_definition_links_target");
        });

        modelBuilder.Entity<DefinitionRevision>(b =>
        {
            b.ToTable("definition_revisions");
            b.HasKey(r => new { r.DefinitionId, r.Revision });
            b.Property(r => r.Content).HasColumnType("jsonb").IsRequired();
            b.Property(r => r.ChangeNote).HasMaxLength(500);
            b.HasOne<ReferenceDefinition>().WithMany().HasForeignKey(r => r.DefinitionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DefinitionSeedMarker>(b =>
        {
            b.ToTable("definition_seed_markers");
            b.HasKey(m => new { m.Type, m.Code });
            b.Property(m => m.Type).HasMaxLength(60);
            b.Property(m => m.Code).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        });

        return modelBuilder;
    }
}

/// <summary>All it takes of a definition to tell its effective status.</summary>
/// <param name="IsActive">Its own state.</param>
public readonly record struct DefinitionState(Guid Id, Guid? ParentId, bool IsActive);

/// <summary>Effective status (FR-DEF-03): inactive when the definition or any ancestor is.</summary>
public static class EffectiveStatus
{
    /// <summary>For each row, whether it and all its ancestors are active. Loads ancestors level by level.</summary>
    public static Task<IReadOnlyDictionary<Guid, bool>> ComputeAsync(
        IQueryable<ReferenceDefinition> all, IReadOnlyCollection<ReferenceDefinition> rows, CancellationToken ct) =>
        ComputeAsync(all, [.. rows.Select(r => new DefinitionState(r.Id, r.ParentId, r.IsActive))], ct);

    /// <summary>The same for rows that were read without their content.</summary>
    public static async Task<IReadOnlyDictionary<Guid, bool>> ComputeAsync(
        IQueryable<ReferenceDefinition> all, IReadOnlyCollection<DefinitionState> rows, CancellationToken ct)
    {
        Dictionary<Guid, (Guid? ParentId, bool Active)> known = rows.ToDictionary(r => r.Id, r => (r.ParentId, r.IsActive));
        HashSet<Guid> pending = [.. rows.Where(r => r.ParentId is { } p && !known.ContainsKey(p)).Select(r => r.ParentId!.Value)];
        for (int depth = 0; pending.Count > 0 && depth < 16; depth++)
        {
            Guid[] ids = [.. pending];
            var parents = await all.AsNoTracking().Where(d => ids.Contains(d.Id))
                .Select(d => new { d.Id, d.ParentId, d.Status }).ToListAsync(ct);
            pending.Clear();
            foreach (var p in parents)
            {
                known[p.Id] = (p.ParentId, p.Status == DefinitionStatus.Active);
                if (p.ParentId is { } next && !known.ContainsKey(next))
                {
                    pending.Add(next);
                }
            }
        }

        Dictionary<Guid, bool> result = [];
        foreach (DefinitionState row in rows)
        {
            bool active = true;
            Guid? current = row.Id;
            for (int guard = 0; current is { } id && guard < 32; guard++)
            {
                if (!known.TryGetValue(id, out (Guid? ParentId, bool Active) entry))
                {
                    break;
                }

                active &= entry.Active;
                current = entry.ParentId;
            }

            result[row.Id] = active;
        }

        return result;
    }

    /// <summary>Every definition below <paramref name="ancestorId"/>, at any depth.</summary>
    public static async Task<HashSet<Guid>> DescendantsAsync(IQueryable<ReferenceDefinition> all, Guid ancestorId, CancellationToken ct)
    {
        HashSet<Guid> found = [];
        List<Guid> frontier = [ancestorId];
        for (int depth = 0; frontier.Count > 0 && depth < 16; depth++)
        {
            Guid[] ids = [.. frontier];
            List<Guid> children = await all.AsNoTracking().Where(d => d.ParentId != null && ids.Contains(d.ParentId.Value))
                .Select(d => d.Id).ToListAsync(ct);
            frontier = [.. children.Where(found.Add)];
        }

        return found;
    }
}

/// <summary>A module's definitions for <see cref="IDefinitionDirectory"/>.</summary>
public sealed class ModuleDefinitionSource<TContext>(TContext db, string module) : IDefinitionSource
    where TContext : DbContext
{
    public string Module => module;

    public async Task<IReadOnlyList<DefinitionSummary>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        Guid[] wanted = [.. ids];
        IQueryable<ReferenceDefinition> all = db.Set<ReferenceDefinition>();
        List<ReferenceDefinition> rows = await all.AsNoTracking().Where(d => wanted.Contains(d.Id)).ToListAsync(ct);
        IReadOnlyDictionary<Guid, bool> effective = await EffectiveStatus.ComputeAsync(all, rows, ct);
        return [.. rows.Select(r => r.ToSummary(effective[r.Id]))];
    }

    public async Task<DefinitionSummary?> FindAsync(string type, string code, CancellationToken ct = default)
    {
        Guid[] ids = await db.Set<ReferenceDefinition>().Where(d => d.Type == type && d.Code == code).Select(d => d.Id).ToArrayAsync(ct);
        return (await GetManyAsync(ids, ct)).SingleOrDefault();
    }
}

/// <summary>
/// The usage a module's definition tables record by themselves: children (by type), links pointing at the definition
/// (by source type and link set; reference attributes are indexed as links named <c>attr:&lt;name&gt;</c>).
/// </summary>
public sealed class ModuleDefinitionUsage<TContext>(TContext db) : IDefinitionUsageProvider
    where TContext : DbContext
{
    public async Task<IReadOnlyList<UsageCount>> CountAsync(Guid definitionId, string type, CancellationToken ct = default)
    {
        var children = await db.Set<ReferenceDefinition>().AsNoTracking().Where(d => d.ParentId == definitionId)
            .GroupBy(d => d.Type).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var links = await db.Set<DefinitionLink>().AsNoTracking().Where(l => l.TargetId == definitionId)
            .GroupBy(l => new { l.SourceType, l.Name }).Select(g => new { g.Key.SourceType, g.Key.Name, Count = g.Count() })
            .ToListAsync(ct);

        return
        [
            .. children.Select(c => new UsageCount(c.Key, c.Count)),
            .. links.Select(l => new UsageCount($"{l.SourceType}.{(l.Name.StartsWith(DefinitionLinks.AttributePrefix, StringComparison.Ordinal) ? l.Name[DefinitionLinks.AttributePrefix.Length..] : l.Name)}", l.Count)),
        ];
    }
}

public static class DefinitionLinks
{
    /// <summary>Link rows that index a reference attribute rather than a link set.</summary>
    public const string AttributePrefix = "attr:";
}

public static class DefinitionMapping
{
    public static DefinitionSummary ToSummary(this ReferenceDefinition d, bool effectivelyActive) =>
        new(d.Id, d.Type, d.Code, d.NameAr, d.NameEn, d.ParentId, d.Sequence, d.IsActive, effectivelyActive && d.IsActive);
}
