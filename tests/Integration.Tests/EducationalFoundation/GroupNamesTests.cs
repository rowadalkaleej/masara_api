using System.Net;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

namespace Integration.Tests.EducationalFoundation;

/// <summary>Naming groups by their ids, however many the list has.</summary>
public sealed class GroupNamesTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Names = "/api/v1/education/groups/names";

    [Fact]
    public async Task GroupsOfTheCallersBranches_AreNamed_AndAnyOtherIdIsLeftOut()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld world = await SchoolWorld.CreateAsync(ahmed, Riyadh, Dammam);
        using HttpClient manager = await StaffAsync(ahmed, "manager", "branch_manager", Riyadh);

        JsonElement name = Assert.Single((await NamesAsync(manager, world.Group2A, world.GroupJ, Guid.NewGuid())).EnumerateArray());
        Assert.Equal((world.Group2A, "الثاني أ", "2A"),
            (name.GetProperty("id").GetGuid(), name.GetProperty("nameAr").GetString(), name.GetProperty("nameEn").GetString()));

        // A group of another branch answers as one that never was.
        Assert.Equal("[]", (await NamesAsync(manager, world.GroupJ)).GetRawText());
        Assert.Equal("[]", (await NamesAsync(manager, Guid.NewGuid())).GetRawText());
        Assert.Equal(2, (await NamesAsync(ahmed, world.Group2A, world.GroupJ)).GetArrayLength());
    }

    [Fact]
    public async Task ItNeedsThePermissionOfTheList_AndTakes100IdsAtMost()
    {
        using HttpClient ahmed = await AhmedAsync();
        await Factory.ExecuteAsync("""
            delete from identity.role_permissions where "PermissionCode" = 'education.groups.view' and "RoleId" = @role
            """, ("role", await Factory.RoleIdAsync("administrative_staff")));
        using HttpClient staff = await StaffAsync(ahmed, "huda", "administrative_staff", Riyadh);
        await SchoolWorld.SendAsync(staff, HttpMethod.Get, $"{Names}?ids={Guid.NewGuid()}", null, HttpStatusCode.Forbidden);

        Assert.Equal("[]", (await NamesAsync(ahmed)).GetRawText());
        Guid[] ids = [.. Enumerable.Range(0, 101).Select(_ => Guid.NewGuid())];
        JsonElement refused = await SchoolWorld.SendAsync(ahmed, HttpMethod.Get, TestApi.WithIds(Names, ids), null, HttpStatusCode.BadRequest);
        Assert.Equal("ids", Assert.Single(refused.GetProperty("errors").EnumerateArray()).GetProperty("field").GetString());
    }

    private static Task<JsonElement> NamesAsync(HttpClient client, params Guid[] ids) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, TestApi.WithIds(Names, ids), null, HttpStatusCode.OK);
}
