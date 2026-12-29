using Integration.Tests.Acceptance;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.SpecialEducation;

/// <summary>masara_docs issue 90: migration <c>GuardianPartOfFilesGoes</c> on templates that still select the part "Photos, videos and files".</summary>
public sealed class GuardianPartOfTemplatesUpgradeTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Before = "20261225000118_AgeRangesAndIepTemplates";

    [Fact]
    public async Task ThePart_LeavesTheTemplates_AndTheOtherPartsStay()
    {
        await using AsyncServiceScope services = Factory.Services.CreateAsyncScope();
        DbContext catalog = CatalogUpgrade.Context(services.ServiceProvider);
        try
        {
            await CatalogUpgrade.DownToAsync(catalog, Before);
            await AddAsync("WITH", """{"guardianSees": ["Services", "PhotosVideosAndFiles", "Progress"], "length": "Months"}""");
            await AddAsync("ONLY", """{"guardianSees": ["PhotosVideosAndFiles"]}""");
            await AddAsync("WITHOUT", """{"guardianSees": ["Placement"]}""");
            await AddAsync("NONE", """{"length": "Months"}""");
        }
        finally
        {
            await catalog.Database.MigrateAsync();
        }

        Assert.Equal(
            """
            NONE {"length": "Months"}
            ONLY {"guardianSees": []}
            WITH {"length": "Months", "guardianSees": ["Services", "Progress"]}
            WITHOUT {"guardianSees": ["Placement"]}
            """,
            await Factory.ScalarAsync<string>(
                """
                select string_agg("Code" || ' ' || "Attributes"::text, E'\n' order by "Code") from catalog.definitions
                where "Type" = 'catalog.iep_template' and "Code" in ('WITH', 'ONLY', 'WITHOUT', 'NONE')
                """),
            ignoreLineEndingDifferences: true);
    }

    private Task AddAsync(string code, string attributes) => Factory.ExecuteAsync("""
        insert into catalog.definitions ("Id", "Type", "Code", "NameAr", "NameEn", "Sequence", "Status", "Attributes", "Links", "Revision", "CreatedAt")
        values (gen_random_uuid(), 'catalog.iep_template', @code, @code, @code, 1, 0, @attributes::jsonb, '{}', 1, now())
        """, ("code", code), ("attributes", attributes));
}
