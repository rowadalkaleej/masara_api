using System.Text.Json;
using Integration.Tests.EducationalFoundation;

namespace Integration.Tests.SpecialEducation;

/// <summary>The school's speech and language assessment, which the starter seed loads from its file.</summary>
public sealed class ChecklistSeedTests(ApiFactory factory) : ChecklistLoadTestBase(factory)
{
    [Fact]
    public async Task TheSeed_LoadsTheSchoolsSpeechAndLanguageAssessment_Once()
    {
        await StarterSeedTests.SeedStarterAsync(Factory);
        using HttpClient layla = await LaylaAsync();

        JsonElement listed = Assert.Single(await ItemsAsync(layla, Checklists));
        Assert.Equal(("التقييم اللغوي الشامل للأطفال", "Comprehensive language assessment"), (listed.GetProperty("nameAr").GetString(), listed.GetProperty("nameEn").GetString()));
        Assert.False(listed.GetProperty("isReviewed").GetBoolean());
        Assert.True(listed.GetProperty("isEffectivelyActive").GetBoolean());

        JsonElement version = await VersionAsync(layla, Id(listed), 1);
        Assert.Equal(["1 current"], await VersionsAsync(layla, Id(listed)));
        Assert.Equal("SLT", version.GetProperty("discipline").GetProperty("code").GetString());
        JsonElement rule = version.GetProperty("masteryRule");
        Assert.Equal((80, 3, true), (rule.GetProperty("percent").GetInt32(), rule.GetProperty("sessions").GetInt32(), rule.GetProperty("consecutive").GetBoolean()));

        // Every item is a yes or no question with its ages, a goal and an objective.
        JsonElement[] items = ItemsOf(version);
        Assert.Equal(133, items.Length);
        Assert.All(items, i =>
        {
            Assert.Equal("YesNo", i.GetProperty("type").GetString());
            Assert.True(i.GetProperty("ageFromMonths").GetInt32() < i.GetProperty("ageToMonths").GetInt32());
            Assert.NotEqual(Guid.Empty, i.GetProperty("objectiveId").GetGuid());
            Assert.NotEmpty(i.GetProperty("homeActivity").GetProperty("en").GetString()!);
        });
        Assert.Equal((62, 71), (items.Count(IsReceptive), items.Count(i => !IsReceptive(i))));
        Assert.Equal((0, 2), Ages(items[0]));
        Assert.Equal((84, 89), Ages(items[^1]));
        Assert.Equal(33, version.GetProperty("sections").GetArrayLength());

        // The school's nine skill areas, as the catalog has them.
        Assert.Equal(
        [
            "EVA-COG-CON 3", "EVA-EL-GEN 18", "EVA-EL-QST 6", "EVA-EL-SENT 23", "EVA-EL-SPCH 19", "EVA-EL-VOC 30", "EVA-FC-PLAY 13", "EVA-RL-INS 3", "EVA-RL-UND 18",
        ], items.GroupBy(i => i.GetProperty("skillArea").GetProperty("code").GetString()!).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}"));
        Assert.Equal(10, (await ItemsAsync(layla, Strategies)).Length);

        // The one text the checklist has twice, for two ages.
        Assert.Equal(["Understands long sentences", "Understands long sentences (from 4 years 6 months)"],
            items.Select(Name).Where(n => n.StartsWith("Understands long sentences", StringComparison.Ordinal)));

        // Seeding again brings nothing twice.
        int[] before = await CountsAsync(layla);
        Assert.Equal(before, await CountsAsync(layla, "review=needed"));
        await StarterSeedTests.SeedStarterAsync(Factory);
        Assert.Equal(before, await CountsAsync(layla));

        static bool IsReceptive(JsonElement item) => item.GetProperty("section").GetProperty("en").GetString()!.StartsWith("Receptive language", StringComparison.Ordinal);

        static (int, int) Ages(JsonElement item) => (item.GetProperty("ageFromMonths").GetInt32(), item.GetProperty("ageToMonths").GetInt32());
    }
}
