using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.Acceptance;

/// <summary>AC-001: administrators can create, edit and list branches; branch codes are unique and fixed.</summary>
public sealed class AC001_ManageBranchesTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Branches = "/api/v1/organization/branches";

    [Fact]
    public async Task Ahmed_CreatesEditsAndListsMakkah_SaraCannotCreate_AndTheCodeIsUniqueAndFixed()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await Factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, Riyadh);

        HttpResponseMessage created = await ahmed.PostAsJsonAsync(TestApi.Url(Branches),
            new { code = "mkk", nameAr = "فرع مكة", nameEn = "Makkah Branch", city = "Makkah" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        JsonElement makkah = await created.ReadAsync<JsonElement>();
        Guid id = makkah.GetProperty("id").GetGuid();
        Assert.Equal("MKK", makkah.GetProperty("code").GetString());

        // Unique: the same code in any case is refused.
        HttpResponseMessage duplicate = await ahmed.PostAsJsonAsync(TestApi.Url(Branches),
            new { code = "MKK", nameAr = "مكرر", nameEn = "Duplicate", city = "Makkah" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("organization.branches.code_taken", await duplicate.CodeAsync());

        // Edit: the name changes, the code cannot (an edit has no code field, and one sent is ignored).
        using HttpRequestMessage edit = new(HttpMethod.Put, TestApi.Url($"{Branches}/{id}"))
        {
            Content = JsonContent.Create(new
            {
                code = "XXX", nameAr = "فرع مكة المكرمة", nameEn = "Makkah Al-Mukarramah", city = "Makkah",
                email = "makkah@masara.test", phoneNumber = (string?)null, address = (string?)null,
            }),
        };
        edit.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{makkah.GetProperty("version").GetUInt32()}\""));
        JsonElement edited = await (await ahmed.SendAsync(edit)).ReadAsync<JsonElement>();
        Assert.Equal("Makkah Al-Mukarramah", edited.GetProperty("nameEn").GetString());
        Assert.Equal("MKK", edited.GetProperty("code").GetString());

        // List: the new branch is there, and search finds it by its new name.
        Assert.Equal(["DMM", "JED", "MKK", "RUH"], await BranchCodesAsync(ahmed));
        JsonElement found = await (await ahmed.GetAsync(TestApi.Url($"{Branches}?search=Mukarramah"))).ReadAsync<JsonElement>();
        Assert.Equal(id, Assert.Single(found.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());

        // Sara manages Riyadh only: she cannot create a branch, and Makkah is not hers to see.
        HttpResponseMessage refused = await sara.PostAsJsonAsync(TestApi.Url(Branches),
            new { code = "TIF", nameAr = "فرع الطائف", nameEn = "Taif Branch", city = "Taif" });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sara.GetAsync(TestApi.Url($"{Branches}/{id}"))).StatusCode);
    }
}
