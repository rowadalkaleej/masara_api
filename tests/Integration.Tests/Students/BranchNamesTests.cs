using System.Net;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>Wherever a student is shown with their branch, its name comes in both languages, so that a page can show it in its own. All values are made up.</summary>
public sealed class BranchNamesTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Students = "/api/v1/students";
    private static readonly (string, string) RiyadhNames = ("فرع الرياض", "Riyadh Branch");
    private static readonly (string, string) JeddahNames = ("فرع جدة", "Jeddah Branch");

    [Fact]
    public async Task StaffSeeTheBranchOfAStudent_InBothLanguages()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        (Guid inRiyadh, Guid guardian) = await GuardianBranchesTests.ChildOfNewGuardianAsync(ahmed, Riyadh);
        await GuardianBranchesTests.ChildOfAsync(ahmed, Jeddah, "1200000702", guardian);

        JsonElement enrolled = await EnrolAsync(ahmed, inRiyadh, school);
        Assert.Equal(RiyadhNames, NamesOf(enrolled));
        Assert.Equal(RiyadhNames, NamesOf(Assert.Single((await GetAsync(ahmed, $"{Students}/{inRiyadh}/enrolments")).EnumerateArray())));

        JsonElement relations = await GetAsync(ahmed, $"{Students}/{inRiyadh}/relations");
        Assert.Equal(JeddahNames, NamesOf(Assert.Single(relations.GetProperty("siblings").EnumerateArray())));
        Assert.Equal([JeddahNames, RiyadhNames], BothNames(relations.GetProperty("family").GetProperty("members")));

        JsonElement parent = await GetAsync(ahmed, $"{Students}/branches/{Riyadh}/parents/{guardian}");
        Assert.Equal([JeddahNames, RiyadhNames], BothNames(parent.GetProperty("children")));
    }

    [Fact]
    public async Task AGuardianSeesTheBranchOfTheirChild_InBothLanguages()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        (Guid child, _) = await GuardianBranchesTests.ChildOfNewGuardianAsync(ahmed, Riyadh);
        await EnrolAsync(ahmed, child, school);
        using HttpClient guardian = await GuardianBranchesTests.SignInGuardianAsync(Factory);

        Assert.Equal(RiyadhNames, NamesOf(Assert.Single((await GetAsync(guardian, $"{Students}/my-children")).EnumerateArray())));

        JsonElement details = await GetAsync(guardian, $"{Students}/my-children/{child}");
        Assert.Equal(RiyadhNames, NamesOf(Assert.Single(details.GetProperty("enrolments").EnumerateArray())));
    }

    private static Task<JsonElement> EnrolAsync(HttpClient client, Guid student, SchoolWorld school) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Students}/{student}/enrolments",
            new { academicYearId = school.Year, gradeId = school.G1, groupId = school.GroupA }, HttpStatusCode.Created);

    private static Task<JsonElement> GetAsync(HttpClient client, string url) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, url, null, HttpStatusCode.OK);

    private static (string?, string?) NamesOf(JsonElement row) =>
        (row.GetProperty("branchNameAr").GetString(), row.GetProperty("branchNameEn").GetString());

    private static IEnumerable<(string?, string?)> BothNames(JsonElement rows) => rows.EnumerateArray().Select(NamesOf).OrderBy(n => n.Item2, StringComparer.Ordinal);
}
