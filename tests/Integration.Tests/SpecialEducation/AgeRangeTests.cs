using System.Net;
using System.Text.Json;
using BuildingBlocks.Definitions;
using Integration.Tests.EducationalFoundation;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.SpecialEducation;

/// <summary>The school's Age ranges: spans of ages in months that never overlap, defined by Layla, the Head
/// Supervisor.</summary>
public sealed class AgeRangeTests(ApiFactory factory) : AgeRangeTestBase(factory)
{
    [Fact]
    public async Task AHeadSupervisor_DefinesAnAgeRange_InMonths_AndNobodyElseDoes()
    {
        using HttpClient layla = await LaylaAsync();
        Guid range = await RangeAsync(layla, "TODDLERS", 0, 36);

        JsonElement read = await GetAsync(layla, $"{Ranges}/{range}");
        Assert.Equal("Range TODDLERS", read.GetProperty("nameEn").GetString());
        Assert.Equal("مدخل TODDLERS", read.GetProperty("nameAr").GetString());
        Assert.True(read.GetProperty("isActive").GetBoolean());
        Assert.Equal(["TODDLERS 0-36"], await RulerAsync(layla));

        await AssertInvalidAsync(layla, Ranges, Range("NEW", null, 48), "attributes.startMonths");
        await AssertInvalidAsync(layla, Ranges, Range("NEW", 36, null), "attributes.endMonths");
        await AssertInvalidAsync(layla, Ranges, Range("NEW", -1, 48), "attributes.startMonths");
        await AssertInvalidAsync(layla, Ranges, Named("NEW", string.Empty, attributes: new { startMonths = 36.5, endMonths = 48 }), "attributes.startMonths");

        // An administrator, the Branch Manager, a Supervisor and a care team member read it.
        foreach (HttpClient reader in await ReadersAsync())
        {
            Assert.Equal(["TODDLERS 0-36"], await RulerAsync(reader));
            await AssertRefusedAsync(reader);
        }

        using HttpClient guardian = await GuardianAsync();
        await SendAsync(guardian, HttpMethod.Get, Ranges, null, HttpStatusCode.Forbidden);
        await AssertRefusedAsync(guardian);
        Assert.Equal(["TODDLERS 0-36"], await RulerAsync(layla));

        async Task AssertRefusedAsync(HttpClient client)
        {
            await SendAsync(client, HttpMethod.Post, Ranges, Range("NEW", 36, 72), HttpStatusCode.Forbidden);
            await EditRangeAsync(client, range, "TODDLERS", 0, 24, HttpStatusCode.Forbidden);
            await SendAsync(client, HttpMethod.Delete, $"{Ranges}/{range}", null, HttpStatusCode.Forbidden);
            foreach (string action in new[] { "activate", "deactivate", "review" })
            {
                await SendAsync(client, HttpMethod.Post, $"{Ranges}/{range}/{action}", null, HttpStatusCode.Forbidden);
            }
        }
    }

    [Fact]
    public async Task NoAgeRange_IsSeeded()
    {
        await StarterSeedTests.SeedStarterAsync(Factory);
        using HttpClient layla = await LaylaAsync();
        Assert.Empty(await RulerAsync(layla));
    }

    [Fact]
    public async Task ARangeThatOverlapsAnother_IsRefused_AndAGapIsNot()
    {
        using HttpClient layla = await LaylaAsync();
        Guid middle = await RangeAsync(layla, "MIDDLE", 24, 48);

        foreach ((int start, int end) in new[] { (0, 25), (47, 60), (30, 40), (24, 48), (0, 72) })
        {
            JsonElement refused = await SendAsync(layla, HttpMethod.Post, Ranges, Range("NEW", start, end), HttpStatusCode.Conflict);
            Assert.Equal("catalog.age_ranges.overlap", refused.GetProperty("code").GetString());
            Assert.Equal(middle, Id(refused.GetProperty("overlaps")));
        }

        foreach ((int start, int end) in new[] { (60, 60), (72, 60) })
        {
            await AssertInvalidAsync(layla, Ranges, Range("NEW", start, end), "attributes.endMonths");
        }

        // One ends where the other starts, or leaves a gap: both are fine. The end is the first month that is not in it.
        await RangeAsync(layla, "BEFORE", 0, 24);
        Guid after = await RangeAsync(layla, "AFTER", 60, 72);
        Assert.Equal(["BEFORE 0-24", "MIDDLE 24-48", "AFTER 60-72"], await RulerAsync(layla));

        // The same holds for an edit.
        await EditRangeAsync(layla, after, "AFTER", 47, 72, HttpStatusCode.Conflict);
        await EditRangeAsync(layla, after, "AFTER", 72, 72, HttpStatusCode.BadRequest);
        await EditRangeAsync(layla, after, "AFTER", 48, 72);
        Assert.Equal(["BEFORE 0-24", "MIDDLE 24-48", "AFTER 48-72"], await RulerAsync(layla));
    }

    [Fact]
    public async Task AnAgeRangeThatWasNeverUsed_IsDeleted()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid range = await RangeAsync(layla, "SLIP", 0, 36);
        Guid service = await LinkableAsync(layla, place, "services", "SERVICE", range);

        // Linked by mistake and unlinked again: nothing uses it any more.
        await SendAsync(layla, HttpMethod.Delete, $"{Ranges}/{range}", null, HttpStatusCode.Conflict);
        await LinkToRangesAsync(layla, $"{Services}/{service}", HttpStatusCode.OK);
        await SendAsync(layla, HttpMethod.Delete, $"{Ranges}/{range}", null, HttpStatusCode.NoContent);

        await SendAsync(layla, HttpMethod.Get, $"{Ranges}/{range}", null, HttpStatusCode.NotFound);
        Assert.Empty(await RulerAsync(layla));
        Assert.Equal("Delete", (await ItemsAsync(layla, $"/api/v1/audit?entity=ReferenceDefinition&entityId={range}"))[0].GetProperty("action").GetString());

        // Its months are free again.
        await RangeAsync(layla, "SLIP", 0, 40);
    }

    [Fact]
    public async Task AnAgeRangeAnEntryIsLinkedTo_IsNotDeleted_AndKeepsItsLinksWhenDeactivated()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        using HttpClient mohamed = await MohamedAsync();
        int start = 0;
        foreach (string kind in LinkableKinds)
        {
            string code = $"FOR-{kind.ToUpperInvariant()}";
            Guid range = await RangeAsync(layla, code, start, start += 12);
            Guid entry = await LinkableAsync(layla, place, kind, "ENTRY", range);
            JsonElement refused = await SendAsync(layla, HttpMethod.Delete, $"{Ranges}/{range}", null, HttpStatusCode.Conflict);
            Assert.Equal("catalog.age_ranges.in_use", refused.GetProperty("code").GetString());

            await SetStateAsync(layla, $"{Ranges}/{range}", false);
            Assert.Equal([code], LinkedRanges(await GetAsync(mohamed, $"{Catalog}/{kind}/{entry}")));
            Assert.Equal([$"{kind} ENTRY"], await LinkedToRangeAsync(mohamed, range));

            // Still in use, whatever its state or the entry's. The entry is saved with it, and nothing new is linked to it.
            await SetStateAsync(layla, $"{Catalog}/{kind}/{entry}", false);
            await SendAsync(layla, HttpMethod.Delete, $"{Ranges}/{range}", null, HttpStatusCode.Conflict);
            await LinkToRangesAsync(layla, $"{Catalog}/{kind}/{entry}", HttpStatusCode.OK, range);
            Guid other = await LinkableAsync(layla, place, kind, "OTHER");
            await LinkToRangesAsync(layla, $"{Catalog}/{kind}/{other}", HttpStatusCode.BadRequest, range);
        }

        // An entry whose only range is inactive does not start to fit every age.
        Guid services = Id((await ItemsAsync(layla, $"{Ranges}?search=FOR-SERVICES")).Single());
        Guid service = Id((await ItemsAsync(layla, Services)).Single(s => s.GetProperty("code").GetString() == "ENTRY"));
        await SetStateAsync(layla, $"{Services}/{service}", true);
        await SendAsync(layla, HttpMethod.Put, $"{Catalog}/standard-set/{service}", null, HttpStatusCode.NoContent);
        JsonElement offered = Assert.Single((await GetAsync(mohamed, $"{Catalog}/offer/services")).EnumerateArray());
        Assert.Equal(services, Id(offered.GetProperty("ageRanges")[0]));
        Assert.False(offered.GetProperty("ageRanges")[0].GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task TheDefaultTemplateOfAnAgeRange_IsNotDeleted_WhileItIsMarked()
    {
        using HttpClient layla = await LaylaAsync();
        Guid range = await RangeAsync(layla, "EARLY", 0, 36);
        Guid template = await TemplateAsync(layla, "EARLY");
        Guid other = await TemplateAsync(layla, "OTHER");
        foreach (Guid linked in new[] { template, other })
        {
            await LinkToRangesAsync(layla, $"{Templates}/{linked}", HttpStatusCode.OK, range);
        }

        await SendAsync(layla, HttpMethod.Put, $"{Ranges}/{range}/default-template/{template}", null, HttpStatusCode.OK);

        await AssertInUseAsync(layla, $"{Templates}/{template}", "catalog.default_template");
        await SendAsync(layla, HttpMethod.Put, $"{Ranges}/{range}/default-template/{other}", null, HttpStatusCode.OK);
        await SendAsync(layla, HttpMethod.Delete, $"{Templates}/{template}", null, HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task AnAgeRangeAnIepHasUsed_IsNotDeleted_AndCanBeDeactivated()
    {
        using HttpClient layla = await LaylaAsync();
        Guid range = await RangeAsync(layla, "USED", 0, 36);
        Guid unused = await RangeAsync(layla, "UNUSED", 36, 72);

        // No IEP exists yet: this host has a module that reports one, as the module of the IEPs will.
        using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddSingleton<IDefinitionUsageProvider>(new IepUsage(range))));
        using HttpClient client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = layla.DefaultRequestHeaders.Authorization;

        JsonElement refused = await SendAsync(client, HttpMethod.Delete, $"{Ranges}/{range}", null, HttpStatusCode.Conflict);
        Assert.Equal("catalog.age_ranges.in_use", refused.GetProperty("code").GetString());
        await SetStateAsync(client, $"{Ranges}/{range}", false);
        await SendAsync(client, HttpMethod.Delete, $"{Ranges}/{range}", null, HttpStatusCode.Conflict);
        await SendAsync(client, HttpMethod.Delete, $"{Ranges}/{unused}", null, HttpStatusCode.NoContent);
        Assert.Equal(["(USED 0-36)"], await RulerAsync(layla));
    }

    private sealed class IepUsage(Guid ageRange) : IDefinitionUsageProvider
    {
        public Task<IReadOnlyList<UsageCount>> CountAsync(Guid definitionId, string type, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<UsageCount>>([new UsageCount("iep.ieps", definitionId == ageRange ? 1 : 0)]);
    }

    [Fact]
    public async Task AnAgeRange_IsRenamedAtAnyTime()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid range = await RangeAsync(layla, "RANGE", 0, 36);
        await RenameAsync("Unused");
        await LinkableAsync(layla, place, "services", "SERVICE", range);
        await RenameAsync("In use");
        await SetStateAsync(layla, $"{Ranges}/{range}", false);
        await RenameAsync("Inactive");

        // Another range took its place on the ruler.
        await RangeAsync(layla, "NEW", 12, 48);
        await RenameAsync("Replaced");
        Assert.Equal(["(RANGE 0-36)", "NEW 12-48"], await RulerAsync(layla));

        async Task RenameAsync(string name)
        {
            JsonElement renamed = await EditRangeAsync(layla, range, "RANGE", 0, 36, name: name);
            Assert.Equal($"{name} RANGE", renamed.GetProperty("nameEn").GetString());
        }
    }

    [Fact]
    public async Task AnInactiveAgeRange_IsOutOfTheWay_AndIsMadeActiveAgainOnlyWhereThereIsRoom()
    {
        using HttpClient layla = await LaylaAsync();
        Guid old = await RangeAsync(layla, "OLD", 0, 36);
        await SetStateAsync(layla, $"{Ranges}/{old}", false);
        Guid young = await RangeAsync(layla, "YOUNG", 0, 24);
        Guid older = await RangeAsync(layla, "OLDER", 36, 72);

        JsonElement refused = await SendAsync(layla, HttpMethod.Post, $"{Ranges}/{old}/activate", null, HttpStatusCode.Conflict);
        Assert.Equal("catalog.age_ranges.overlap", refused.GetProperty("code").GetString());
        Assert.Equal(young, Id(refused.GetProperty("overlaps")));

        // Nor does it move the range it touches, or is it moved, while it is inactive.
        await EditRangeAsync(layla, old, "OLD", 0, 40);
        await EditRangeAsync(layla, old, "OLD", 24, 36);
        await EditRangeAsync(layla, young, "YOUNG", 0, 20);
        Assert.Equal(["YOUNG 0-20", "(OLD 24-36)", "OLDER 36-72"], await RulerAsync(layla));

        await SetStateAsync(layla, $"{Ranges}/{old}", true);
        Assert.Equal(["YOUNG 0-20", "OLD 24-36", "OLDER 36-72"], await RulerAsync(layla));
        await EditRangeAsync(layla, old, "OLD", 24, 40);
        Assert.Equal(["YOUNG 0-20", "OLD 24-40", "OLDER 40-72"], await RulerAsync(layla));
        await SetStateAsync(layla, $"{Ranges}/{older}", false);
    }

    [Fact]
    public async Task MovingTheEndOfARange_MovesTheStartOfTheNextOne_WhenTheyTouch()
    {
        using HttpClient layla = await LaylaAsync();
        Guid first = await RangeAsync(layla, "FIRST", 0, 36);
        Guid second = await RangeAsync(layla, "SECOND", 36, 72);
        await RangeAsync(layla, "THIRD", 84, 120);

        await EditRangeAsync(layla, first, "FIRST", 0, 48);
        Assert.Equal(["FIRST 0-48", "SECOND 48-72", "THIRD 84-120"], await RulerAsync(layla));
        await EditRangeAsync(layla, first, "FIRST", 0, 24);
        Assert.Equal(["FIRST 0-24", "SECOND 24-72", "THIRD 84-120"], await RulerAsync(layla));

        // A gap in between: the next one stays, until the moved end would overlap it.
        await EditRangeAsync(layla, second, "SECOND", 24, 80);
        await EditRangeAsync(layla, second, "SECOND", 24, 90, HttpStatusCode.Conflict);

        // The next range is never pushed away whole.
        await EditRangeAsync(layla, first, "FIRST", 0, 80, HttpStatusCode.Conflict);
        await EditRangeAsync(layla, first, "FIRST", 0, 100, HttpStatusCode.Conflict);
        Assert.Equal(["FIRST 0-24", "SECOND 24-80", "THIRD 84-120"], await RulerAsync(layla));

        // Moving a start moves nothing else: earlier overlaps the one before, later leaves a gap.
        await EditRangeAsync(layla, second, "SECOND", 20, 80, HttpStatusCode.Conflict);
        await EditRangeAsync(layla, second, "SECOND", 30, 80);
        Assert.Equal(["FIRST 0-24", "SECOND 30-80", "THIRD 84-120"], await RulerAsync(layla));

        // The next range's own history shows that it moved, and by whom.
        await EditRangeAsync(layla, second, "SECOND", 24, 80);
        await EditRangeAsync(layla, first, "FIRST", 0, 40);
        JsonElement moved = (await ItemsAsync(layla, $"/api/v1/audit?entity=ReferenceDefinition&entityId={second}"))[0];
        Assert.Equal("layla@masara.test", moved.GetProperty("userEmail").GetString());
        Assert.Equal(["Attributes"], Texts(moved.GetProperty("changedColumns")));
    }
}
