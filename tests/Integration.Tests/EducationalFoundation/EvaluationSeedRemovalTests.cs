using BuildingBlocks;
using Integration.Tests.Acceptance;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.EducationalFoundation;

/// <summary>Migration <c>RemoveEvaluationMetricSeed</c> on a database seeded before the evaluation items were
/// retired: the seeded rows go, and everything the school made stays.</summary>
public sealed class EvaluationSeedRemovalTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Area = "catalog.skill_category";
    private const string Skill = "catalog.skill";

    [Fact]
    public async Task Upgrading_DeletesTheSeededItems_AndKeepsWhatTheSchoolMade()
    {
        long before = await Factory.ScalarAsync<long>("select count(*) from catalog.definitions");
        Guid admin = await Factory.UserIdAsync(ApiFactory.Ahmed);
        await using AsyncServiceScope services = Factory.Services.CreateAsyncScope();
        DbContext catalog = services.ServiceProvider.GetServices<ModuleDbContextType>()
            .Select(t => (DbContext)services.ServiceProvider.GetRequiredService(t.ContextType))
            .Single(c => c.Model.GetDefaultSchema() == "catalog");
        Guid own;
        Guid other;
        try
        {
            await catalog.GetService<IMigrator>().MigrateAsync("20261210215601_RemoveSheetEvaluationSeed");

            Guid area = await AddAsync(Area, "EVA-COG-CON", null, null);
            Guid seeded = await AddAsync(Skill, "EVS-MATCH", area, null);
            Guid usedArea = await AddAsync(Area, "EVA-COG-ATT", null, null);
            await AddAsync(Skill, "EVS-ATTN5", usedArea, null);
            own = await AddAsync(Skill, "OWN-1", usedArea, admin);
            await AddAsync(Skill, "EVS-SORT", null, admin);
            await AddAsync(Skill, "EVS-NOT-SEEDED", null, null);

            other = await AddAsync(Skill, "OWN-2", null, admin);

            // The school's own skill asks for a seeded one and for another of its own.
            foreach (Guid target in new[] { seeded, other })
            {
                await Factory.ExecuteAsync("""
                    insert into catalog.definition_links ("SourceId", "Name", "TargetId", "SourceType", "TargetType")
                    values (@s, 'prerequisites', @t, 'catalog.skill', 'catalog.skill')
                    """, ("s", own), ("t", target));
            }

            // A reference attribute is indexed among the links, and is not part of their mirror.
            await Factory.ExecuteAsync("""
                insert into catalog.definition_links ("SourceId", "Name", "TargetId", "SourceType", "TargetType")
                values (@s, 'attr:subject', gen_random_uuid(), 'catalog.skill', 'education.subject')
                """, ("s", own));
            await Factory.ExecuteAsync("""
                update catalog.definitions set "Links" = jsonb_build_object('prerequisites', jsonb_build_array(@t::text, @k::text)) where "Id" = @s
                """, ("s", own), ("t", seeded), ("k", other));
            await Factory.ExecuteAsync("""
                insert into catalog.definition_revisions ("DefinitionId", "Revision", "Content", "CreatedAt") values (@d, 1, '{}', now())
                """, ("d", seeded));
            await Factory.ExecuteAsync("""
                insert into catalog.definition_seed_markers ("Type", "Code", "SeededAt") values ('catalog.skill', 'EVS-MATCH', now())
                """);
        }
        finally
        {
            await catalog.Database.MigrateAsync();
        }

        Assert.Equal(["EVA-COG-ATT", "EVS-NOT-SEEDED", "EVS-SORT", "OWN-1", "OWN-2"], await Factory.ScalarAsync<string[]>("""
            select array_agg("Code"::text order by "Code" collate "C") from catalog.definitions where "Code" like 'EV%' or "Code" like 'OWN-%'
            """));
        Assert.Equal(before + 5, await Factory.ScalarAsync<long>("select count(*) from catalog.definitions"));
        Assert.Equal([other], await Factory.ScalarAsync<Guid[]>(
            "select array_agg(\"TargetId\") from catalog.definition_links where \"SourceId\" = @s and \"Name\" = 'prerequisites'", ("s", own)));
        Assert.Equal($$"""{"prerequisites": ["{{other}}"]}""", await Factory.ScalarAsync<string>(
            "select \"Links\"::text from catalog.definitions where \"Id\" = @s", ("s", own)));
        Assert.Equal(0L, await Factory.ScalarAsync<long>(
            "select count(*) from catalog.definition_revisions r where not exists (select 1 from catalog.definitions d where d.\"Id\" = r.\"DefinitionId\")"));
        Assert.Equal(0L, await Factory.ScalarAsync<long>("select count(*) from catalog.definition_seed_markers where \"Code\" = 'EVS-MATCH'"));
    }

    /// <summary>A row as the old seed (no creator) or an administrator left it.</summary>
    private async Task<Guid> AddAsync(string type, string code, Guid? parent, Guid? createdBy)
    {
        var id = Guid.CreateVersion7();
        await Factory.ExecuteAsync("""
            insert into catalog.definitions
                ("Id", "Type", "Code", "NameAr", "NameEn", "ParentId", "Sequence", "Status", "Attributes", "Links", "Revision", "CreatedAt", "CreatedBy")
            values (@id, @type, @code, @code, @code, nullif(@parent, '')::uuid, 1, 1, '{}', '{}', 1, now(), nullif(@by, '')::uuid)
            """, ("id", id), ("type", type), ("code", code), ("parent", parent?.ToString() ?? ""), ("by", createdBy?.ToString() ?? ""));
        return id;
    }
}
