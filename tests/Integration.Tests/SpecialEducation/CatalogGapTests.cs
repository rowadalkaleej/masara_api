using System.Net;
using System.Text.Json;
using Integration.Tests.EducationalFoundation;

namespace Integration.Tests.SpecialEducation;

/// <summary>Missing links: a warning when an entry is saved, never an error, and a row of the catalog gaps list until the
/// link is added.</summary>
public sealed class CatalogGapTests(ApiFactory factory) : MedicalLinkTestBase(factory)
{
    private const string Gaps = $"{Catalog}/gaps";

    [Fact]
    public async Task AnActiveCategoryOrDiagnosis_WithoutARequiredSpecialization_IsAGap_UntilItHasOne()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid category = await CategoryAsync(layla, "CAT");
        Guid diagnosis = await DiagnosisAsync(layla, "DX", category);
        Guid speech = await EntryAsync(layla, place, "specializations", "SPEECH");
        const string gap = "NoRequiredSpecialization";
        Assert.Equal(["CAT", "DX"], await GapsAsync(layla, gap));

        // One of its own closes the diagnosis; one on the category closes both.
        await LinkAsync(layla, $"{Diagnoses}/{diagnosis}", speech);
        Assert.Equal(["CAT"], await GapsAsync(layla, gap));
        await UnlinkAsync(layla, $"{Diagnoses}/{diagnosis}", speech);
        await LinkAsync(layla, $"{Categories}/{category}", speech);
        Assert.Empty(await GapsAsync(layla, gap));

        // A specialization that is no longer in use is asked of nobody.
        await SetStateAsync(layla, $"{Specializations}/{speech}", false);
        Assert.Equal(["CAT", "DX"], await GapsAsync(layla, gap));

        await SetStateAsync(layla, $"{Diagnoses}/{diagnosis}", false);
        Assert.Equal(["CAT"], await GapsAsync(layla, gap));
        await SetStateAsync(layla, $"{Diagnoses}/{diagnosis}", true);
        await SetStateAsync(layla, $"{Categories}/{category}", false);
        Assert.Empty(await GapsAsync(layla, gap));
    }

    [Theory]
    [InlineData("disciplines", "NoDiscipline")]
    [InlineData("skill-items", "NoSkillItem")]
    public async Task AnActiveDiagnosis_WithoutADisciplineOrASkillItem_IsAGap_AndAnInheritedLinkCounts(string kind, string gap)
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid category = await CategoryAsync(layla, "CAT");
        Guid first = await DiagnosisAsync(layla, "FIRST", category);
        await DiagnosisAsync(layla, "SECOND", category);
        Guid entry = await EntryAsync(layla, place, kind, "ENTRY");

        // The category itself is no gap: its diagnoses may each have their own.
        Assert.Equal(["FIRST", "SECOND"], await GapsAsync(layla, gap));
        await LinkAsync(layla, $"{Diagnoses}/{first}", entry);
        Assert.Equal(["SECOND"], await GapsAsync(layla, gap));
        await LinkAsync(layla, $"{Categories}/{category}", entry);
        Assert.Empty(await GapsAsync(layla, gap));

        // Linked to nothing but an inactive entry, a diagnosis brings none.
        await SetStateAsync(layla, $"{Catalog}/{kind}/{entry}", false);
        Assert.Equal(["FIRST", "SECOND"], await GapsAsync(layla, gap));
        await SetStateAsync(layla, $"{Diagnoses}/{first}", false);
        Assert.Equal(["SECOND"], await GapsAsync(layla, gap));
    }

    [Fact]
    public async Task ASkillItem_WithoutAnObjective_IsAGap_ExactlyWhenAWeakPointWouldFindNone()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid item = await RatedItemAsync(layla, place, "ITEM");
        await RatedItemAsync(layla, place, "OTHER");
        const string gap = "NoObjective";
        Assert.Equal(["ITEM", "OTHER"], await GapsAsync(layla, gap));

        object wording = new { condition = new { ar = "شرط", en = "Given" }, criterion = new { ar = "معيار", en = "Right" } };
        Guid objective = await CreateAsync(layla, Objectives, Named("OBJ", parentId: place.Goal, attributes: wording, links: new { skillItems = new[] { item } }));
        Assert.Equal(["OTHER"], await GapsAsync(layla, gap));

        foreach (string url in new[] { $"{Objectives}/{objective}", $"{Goals}/{place.Goal}" })
        {
            await SetStateAsync(layla, url, false);
            Assert.Empty((await GetAsync(layla, $"{SkillItems}/{item}/objectives")).EnumerateArray());
            Assert.Equal(["ITEM", "OTHER"], await GapsAsync(layla, gap));
            await SetStateAsync(layla, url, true);
            Assert.Equal(["OTHER"], await GapsAsync(layla, gap));
        }

        // An item that is not in use needs none.
        await SetStateAsync(layla, $"{SkillAreas}/{place.SkillArea}", false);
        Assert.Empty(await GapsAsync(layla, gap));
    }

    [Fact]
    public async Task ADiscipline_WithoutASessionForm_IsAGap_OnlyWhileTheSharedDefaultFormIsMissingToo()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        await CreateAsync(layla, Disciplines, Named("MOTOR"));
        string shared = await SharedDefaultAsync(layla);
        const string gap = "NoSessionForm";
        Assert.Empty(await GapsAsync(layla, gap));

        await SetStateAsync(layla, shared, false);
        Assert.Equal(["DISC", "MOTOR"], await GapsAsync(layla, gap));
        Guid form = await EntryAsync(layla, place, "session-forms", "FORM");
        Assert.Equal(["MOTOR"], await GapsAsync(layla, gap));
        await SetStateAsync(layla, $"{SessionForms}/{form}", false);
        Assert.Equal(["DISC", "MOTOR"], await GapsAsync(layla, gap));

        await SetStateAsync(layla, shared, true);
        Assert.Empty(await GapsAsync(layla, gap));
    }

    [Fact]
    public async Task EachRow_OpensTheEntryToFix_AndTheListIsReadByTheStaff_NotByAGuardian()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid category = await CategoryAsync(layla, "CAT");
        Guid diagnosis = await DiagnosisAsync(layla, "DX", category);
        Guid item = await RatedItemAsync(layla, place, "ITEM");
        await SetStateAsync(layla, await SharedDefaultAsync(layla), false);

        // By gap, then by code: every gap of the catalog, whatever the branch of who asks.
        JsonElement[] rows = [.. (await GetAsync(layla, Gaps)).EnumerateArray()];
        Assert.Equal(
            [("NoRequiredSpecialization", category), ("NoRequiredSpecialization", diagnosis), ("NoDiscipline", diagnosis), ("NoSkillItem", diagnosis),
             ("NoObjective", item), ("NoSessionForm", place.Discipline)],
            rows.Select(r => (r.GetProperty("gap").GetString()!, Id(r.GetProperty("entry")))));
        foreach (JsonElement row in rows)
        {
            JsonElement entry = await GetAsync(layla, $"{Catalog}/{row.GetProperty("segment").GetString()}/{Id(row.GetProperty("entry"))}");
            Assert.Equal(entry.GetProperty("nameAr").GetString(), row.GetProperty("entry").GetProperty("nameAr").GetString());
            Assert.Contains(row.GetProperty("gap").GetString(), Texts(entry.GetProperty("warnings")));
        }

        string all = (await GetAsync(layla, Gaps)).GetRawText();
        foreach (HttpClient reader in await ReadersAsync())
        {
            Assert.Equal(all, (await GetAsync(reader, Gaps)).GetRawText());
        }

        using HttpClient guardian = await GuardianAsync();
        await SendAsync(guardian, HttpMethod.Get, Gaps, null, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AnEntrySavedWithAMissingLink_IsSaved_WithAWarning_AndUsableAtOnce()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        await SetStateAsync(layla, await SharedDefaultAsync(layla), false);

        JsonElement category = await SaveAsync(Categories, Named("CAT"), "NoRequiredSpecialization");
        object body = Named("DX", parentId: Id(category));
        JsonElement diagnosis = await SaveAsync(Diagnoses, body, "NoRequiredSpecialization", "NoDiscipline", "NoSkillItem");
        await SaveAsync(SkillItems, Named("ITEM", parentId: place.SkillArea, attributes: new { type = "YesNo", discipline = place.Discipline }), "NoObjective");
        await SaveAsync(Disciplines, Named("MOTOR"), "NoSessionForm");

        // An edit warns the same, and so does a change of a link; with nothing missing there is no warning.
        string url = $"{Diagnoses}/{Id(diagnosis)}";
        Assert.Equal(["NoRequiredSpecialization", "NoDiscipline", "NoSkillItem"],
            Texts((await SendAsync(layla, HttpMethod.Put, url, body, HttpStatusCode.OK)).GetProperty("warnings")));
        Assert.Equal(["NoRequiredSpecialization", "NoSkillItem"], Texts((await LinkAsync(layla, url, place.Discipline)).GetProperty("warnings")));
        Assert.Equal(["NoRequiredSpecialization", "NoDiscipline", "NoSkillItem"], Texts((await UnlinkAsync(layla, url, place.Discipline)).GetProperty("warnings")));
        foreach (string kind in new[] { "specializations", "disciplines", "skill-items" })
        {
            await LinkAsync(layla, url, await EntryAsync(layla, place, kind, $"X-{kind.ToUpperInvariant()}"));
        }

        Assert.Empty(Texts((await SendAsync(layla, HttpMethod.Put, url, body, HttpStatusCode.OK)).GetProperty("warnings")));
        Assert.Empty(Texts((await GetAsync(layla, $"{url}/links")).GetProperty("warnings")));

        async Task<JsonElement> SaveAsync(string list, object entry, params string[] warnings)
        {
            JsonElement saved = await SendAsync(layla, HttpMethod.Post, list, entry, HttpStatusCode.Created);
            Assert.Equal(warnings, Texts(saved.GetProperty("warnings")));
            Assert.Contains(Id(saved), (await GetAsync(layla, $"{list}/lookup")).EnumerateArray().Select(Id));
            return saved;
        }
    }

    [Fact]
    public async Task AfterTheSeed_OnlyTheActiveDiagnosesMissLinks_AndNothingIsSeededForThem()
    {
        await StarterSeedTests.SeedStarterAsync(Factory);
        using HttpClient layla = await LaylaAsync();

        Assert.Equal(["ADHD", "ASD", "ID", "SLD"], await GapsAsync(layla, "NoDiscipline"));
        Assert.Equal(["ADHD", "ASD", "ID", "SLD"], await GapsAsync(layla, "NoSkillItem"));
        Assert.Equal(8, (await GetAsync(layla, Gaps)).GetArrayLength());

        // No later step is offered anything before a maintainer links it or puts it in the standard set.
        Guid autism = Id(Assert.Single(await ItemsAsync(layla, $"{Diagnoses}?status=active&search=ASD")));
        foreach (string kind in OfferedKinds)
        {
            Assert.Empty((await GetAsync(layla, $"{Catalog}/offer/{kind}?diagnoses={autism}")).EnumerateArray());
        }
    }

    /// <summary>The codes of the entries that have one gap.</summary>
    private static async Task<string[]> GapsAsync(HttpClient client, string gap) =>
        [.. (await GetAsync(client, Gaps)).EnumerateArray().Where(r => r.GetProperty("gap").GetString() == gap)
            .Select(r => r.GetProperty("entry").GetProperty("code").GetString()!)];
}
