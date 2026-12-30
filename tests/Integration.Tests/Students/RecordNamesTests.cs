using System.Net;
using System.Text.Json;
using Integration.Tests.Erasure;

namespace Integration.Tests.Students;

/// <summary>Naming what a student's history points to by its id: the entries of the lists, active or not, and families.</summary>
public sealed class RecordNamesTests(ApiFactory factory) : ErasureTestBase(factory)
{
    private const string Lists = $"{Students}/lists/names";
    private const string Families = $"{Students}/families/names";

    [Fact]
    public async Task InactiveNationalitiesAndEducationLevels_AreNamed()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        Guid level = (await GetAsync(sara, $"{Students}/lists/education-levels")).EnumerateArray().First().GetProperty("id").GetGuid();
        await Factory.ExecuteAsync("""
            update students.nationalities set "IsActive" = false where "Id" = @saudi;
            update students.education_levels set "IsActive" = false where "Id" = @level
            """, ("saudi", saudi), ("level", level));

        var names = (await GetAsync(sara, TestApi.WithIds(Lists, saudi, level, Guid.NewGuid()))).EnumerateArray()
            .ToDictionary(n => n.GetProperty("id").GetGuid());

        Assert.Equal(new HashSet<Guid> { saudi, level }, [.. names.Keys]);
        Assert.Equal("Saudi Arabia", names[saudi].GetProperty("nameEn").GetString());
        Assert.NotEmpty(names[level].GetProperty("nameAr").GetString()!);
    }

    [Fact]
    public async Task AFamily_HasTheFamilyNameOfItsEldestChildHere_AndItsCardNumber()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Guid family = await FamilyOfAsync(await RegisterAsync(sara, "1700000701"));
        Guid elsewhere = await FamilyOfAsync((await StudentFileTests.RegisterWithGuardianAsync(
            ahmed, Jeddah, await StudentFileTests.SaudiAsync(ahmed), "1700000702")).GetProperty("id").GetGuid());

        JsonElement name = Assert.Single((await GetAsync(sara, TestApi.WithIds(Families, family))).EnumerateArray());
        Assert.Equal((family, "التجريبي", "Test"),
            (name.GetProperty("id").GetGuid(), name.GetProperty("nameAr").GetString(), name.GetProperty("nameEn").GetString()));
        Assert.Equal(JsonValueKind.Null, name.GetProperty("familyCardNumber").ValueKind);

        await SchoolWorld.SendAsync(sara, HttpMethod.Put, $"{Students}/families/{family}", new { familyCardNumber = "4455" }, HttpStatusCode.OK);
        name = Assert.Single((await GetAsync(sara, TestApi.WithIds(Families, family))).EnumerateArray());
        Assert.Equal("4455", name.GetProperty("familyCardNumber").GetString());

        // A Branch Manager of Riyadh and a teacher in Jeddah: the family there and one that never was answer alike.
        Assert.Equal("[]", (await GetAsync(sara, TestApi.WithIds(Families, elsewhere))).GetRawText());
        Assert.Equal("[]", (await GetAsync(sara, TestApi.WithIds(Families, Guid.CreateVersion7()))).GetRawText());
        Assert.Equal(2, (await GetAsync(ahmed, TestApi.WithIds(Families, family, elsewhere))).GetArrayLength());
    }

    /// <summary>A brother in another branch has a name of his own there, which this reader may not have in their list.</summary>
    [Fact]
    public async Task AFamilyInTwoBranches_IsNamedByTheChildOfTheBranchThatTheReaderSees()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Guid child = await RegisterAsync(ahmed, "1700000703");
        Guid brother = await RegisterBrotherAsync(ahmed, "1700000704", "1700000703");
        Guid family = await FamilyOfAsync(child);
        Assert.Equal(family, await FamilyOfAsync(brother));
        await Factory.ExecuteAsync("""
            update students.students set "BranchId" = @jeddah, "DateOfBirth" = '2010-01-01', "FamilyNameAr" = 'الآخر' where "Id" = @brother
            """, ("jeddah", Jeddah), ("brother", brother));

        Assert.Equal("التجريبي", Assert.Single((await GetAsync(sara, TestApi.WithIds(Families, family))).EnumerateArray()).GetProperty("nameAr").GetString());
        Assert.Equal("الآخر", Assert.Single((await GetAsync(ahmed, TestApi.WithIds(Families, family))).EnumerateArray()).GetProperty("nameAr").GetString());
    }

    /// <summary>A guardian of the family and staff who may not see the relations anywhere get no name, not even of this child.</summary>
    [Fact]
    public async Task AFamily_IsNamedOnlyForWhoeverSeesTheRelations()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Guid child = await RegisterAsync(sara, "1700000705");
        await FamilyTests.AddGuardianAsync(sara, child, new
        {
            parent = FamilyTests.Father("2900000705", GuardianBranchesTests.GuardianPhone, "f705@parents.test"),
            link = new { relation = "Uncle", hasAccess = true },
        });
        string url = TestApi.WithIds(Families, await FamilyOfAsync(child));
        Assert.Equal(1, (await GetAsync(sara, url)).GetArrayLength());

        using HttpClient guardian = await GuardianBranchesTests.SignInGuardianAsync(Factory);
        Assert.Equal(1, (await GetAsync(guardian, $"{Students}/my-children")).GetArrayLength());
        Assert.Equal("[]", (await GetAsync(guardian, url)).GetRawText());

        using HttpClient teacher = await StaffAsync(ahmed, "huda", "teacher", Riyadh);
        Assert.DoesNotContain("students.relations.view", await PermissionsAsync(teacher));
        Assert.Equal("[]", (await GetAsync(teacher, url)).GetRawText());
    }

    [Theory]
    [InlineData(Lists)]
    [InlineData(Families)]
    public async Task ItNeedsASignIn_AndTakes100IdsAtMost(string url)
    {
        using HttpClient sara = await SaraAsync();
        using HttpClient nobody = Factory.CreateClient();
        await SchoolWorld.SendAsync(nobody, HttpMethod.Get, TestApi.WithIds(url, Guid.NewGuid()), null, HttpStatusCode.Unauthorized);

        Assert.Equal("[]", (await GetAsync(sara, url)).GetRawText());
        Guid[] ids = [.. Enumerable.Range(0, 101).Select(_ => Guid.NewGuid())];
        JsonElement refused = await SchoolWorld.SendAsync(sara, HttpMethod.Get, TestApi.WithIds(url, ids), null, HttpStatusCode.BadRequest);
        Assert.Equal("ids", Assert.Single(refused.GetProperty("errors").EnumerateArray()).GetProperty("field").GetString());
    }

    private static Task<JsonElement> GetAsync(HttpClient client, string url) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, url, null, HttpStatusCode.OK);

    private Task<Guid> FamilyOfAsync(Guid student) =>
        Factory.ScalarAsync<Guid>("select \"FamilyId\" from students.students where \"Id\" = @id", ("id", student));
}
