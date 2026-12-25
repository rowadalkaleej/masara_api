using System.Net;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

namespace Integration.Tests.Identity;

/// <summary>Someone with a staff role and the Parent role works in one portal at a time: <c>me/branches</c> and
/// <c>me/permissions</c> answer for the portal asked for, and nothing else changes. All values are made up.</summary>
public sealed class PortalTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Me = "/api/v1/identity/me";
    private const string MyChildrenView = "students.my_children.view";

    private static readonly string[] Both = ["staff", "guardian"];

    [Fact]
    public async Task ATeacherWithAChildInAnotherBranch_HasEachBranchInItsOwnPortal()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient salma = await TeacherInRiyadhWithAChildInJeddahAsync(ahmed);
        salma.WorkIn(Riyadh);

        JsonElement riyadh = Assert.Single(await MyBranchesAsync(salma, "staff"));
        Assert.Equal("RUH", GuardianBranchesTests.Code(riyadh));
        Assert.Equal(["teacher"], GuardianBranchesTests.RoleKeys(riyadh));
        JsonElement staff = await MyPermissionsAsync(salma, "staff");
        AssertPortal(staff, "staff", Both);
        Assert.Equal(await PermissionsOfRoleAsync("teacher"), Codes(staff));
        Assert.DoesNotContain(MyChildrenView, Codes(staff));
        Assert.True(staff.GetProperty("isGuardian").GetBoolean());

        salma.WorkIn(Jeddah);
        JsonElement jeddah = Assert.Single(await MyBranchesAsync(salma, "guardian"));
        Assert.Equal("JED", GuardianBranchesTests.Code(jeddah));
        Assert.Equal(["parent"], GuardianBranchesTests.RoleKeys(jeddah));
        JsonElement guardian = await MyPermissionsAsync(salma, "guardian");
        AssertPortal(guardian, "guardian", Both);
        Assert.Equal(await PermissionsOfRoleAsync("parent"), Codes(guardian));
        Assert.Contains(MyChildrenView, Codes(guardian));
        Assert.True(guardian.GetProperty("isGuardian").GetBoolean());
    }

    [Fact]
    public async Task AnOrganizationWideStaffRole_ListsEveryBranchWithoutTheParentRole()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid huda = await CreateUserAsync(ahmed, "huda", "special_education_supervisor");
        await GuardianBranchesTests.ChildOfAsync(ahmed, Jeddah, "1200000701", huda);
        using HttpClient client = await SignInNewUserAsync("huda");

        JsonElement[] staff = await MyBranchesAsync(client, "staff");
        Assert.Equal(["DMM", "JED", "RUH"], staff.Select(GuardianBranchesTests.Code));
        Assert.All(staff, b => Assert.Equal(["special_education_supervisor"], GuardianBranchesTests.RoleKeys(b)));
        Assert.Equal(await PermissionsOfRoleAsync("special_education_supervisor"), Codes(await MyPermissionsAsync(client, "staff")));

        Assert.Equal(["JED"], (await MyBranchesAsync(client, "guardian")).Select(GuardianBranchesTests.Code));
    }

    [Fact]
    public async Task AnAdministratorWhoIsAGuardian_HasOnlyTheParentRoleInTheGuardianPortal()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid ahmedId = await Factory.UserIdAsync(ApiFactory.Ahmed);
        await GuardianBranchesTests.ChildOfAsync(ahmed, Riyadh, "1200000701", ahmedId);
        await GuardianBranchesTests.ChildOfAsync(ahmed, Jeddah, "1200000702", ahmedId);
        await GuardianBranchesTests.DeactivateAsync(ahmed, Riyadh);

        Assert.Equal(await PermissionsOfRoleAsync("parent"), Codes(await MyPermissionsAsync(ahmed, "guardian")));
        JsonElement jeddah = Assert.Single(await MyBranchesAsync(ahmed, "guardian"));
        Assert.Equal("JED", GuardianBranchesTests.Code(jeddah));
        Assert.Equal(["parent"], GuardianBranchesTests.RoleKeys(jeddah));

        // The staff role manages branches, so it still lists the inactive one.
        JsonElement[] staff = await MyBranchesAsync(ahmed, "staff");
        Assert.Equal(["DMM", "JED", "RUH"], staff.Select(GuardianBranchesTests.Code));
        Assert.All(staff, b => Assert.Equal(["company_admin"], GuardianBranchesTests.RoleKeys(b)));
        Assert.Equal(await PermissionsOfRoleAsync("company_admin"), Codes(await MyPermissionsAsync(ahmed, "staff")));
    }

    [Fact]
    public async Task WhenTheOnlyWorkBranchIsDeactivated_TheStaffPortalIsStillHeld_AndTheGuardianPortalWorks()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient salma = await TeacherInRiyadhWithAChildInJeddahAsync(ahmed);

        await GuardianBranchesTests.DeactivateAsync(ahmed, Riyadh);

        Assert.Empty(await MyBranchesAsync(salma, "staff"));
        JsonElement staff = await MyPermissionsAsync(salma, "staff");
        AssertPortal(staff, "staff", Both);
        Assert.Empty(Codes(staff));

        Assert.Equal(["JED"], (await MyBranchesAsync(salma, "guardian")).Select(GuardianBranchesTests.Code));
        JsonElement guardian = await MyPermissionsAsync(salma, "guardian");
        AssertPortal(guardian, "guardian", Both);
        Assert.Equal(await PermissionsOfRoleAsync("parent"), Codes(guardian));
    }

    [Fact]
    public async Task WhoeverHoldsOnePortal_GetsItWhateverTheyAskFor_WithTheSameAnswer()
    {
        using HttpClient ahmed = await AhmedAsync();
        await GuardianBranchesTests.ChildOfNewGuardianAsync(ahmed, Jeddah);
        using HttpClient guardian = await GuardianBranchesTests.SignInGuardianAsync(Factory);
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);

        foreach ((HttpClient client, string held) in new[] { (mohamed, "staff"), (guardian, "guardian") })
        {
            string[] branches = Raw(await MyBranchesAsync(client, null));
            JsonElement before = await MyPermissionsAsync(client, null);
            Assert.NotEmpty(branches);
            Assert.NotEmpty(Codes(before));
            AssertPortal(before, null, [held]);

            foreach (string asked in Both)
            {
                Assert.Equal(branches, Raw(await MyBranchesAsync(client, asked)));
                JsonElement answer = await MyPermissionsAsync(client, asked);
                AssertPortal(answer, held, [held]);
                Assert.Equal(Codes(before), Codes(answer));
                Assert.Equal(held == "guardian", answer.GetProperty("isGuardian").GetBoolean());
            }
        }
    }

    [Fact]
    public async Task WithoutThePortal_AllRolesAnswerTogether_AndThePortalsHeldAreNamed()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient salma = await TeacherInRiyadhWithAChildInJeddahAsync(ahmed);
        salma.WorkIn(Riyadh);

        JsonElement[] branches = await MyBranchesAsync(salma, null);
        Assert.Equal(["DMM", "JED", "RUH"], branches.Select(GuardianBranchesTests.Code));
        Assert.Equal(["parent", "teacher"], GuardianBranchesTests.RoleKeys(branches[2]).Order(StringComparer.Ordinal));
        JsonElement permissions = await MyPermissionsAsync(salma, null);
        AssertPortal(permissions, null, Both);
        Assert.Equal(
            (await PermissionsOfRoleAsync("teacher")).Union(await PermissionsOfRoleAsync("parent")).Order(StringComparer.Ordinal),
            Codes(permissions));
    }

    [Fact]
    public async Task ThePortal_IsReadInAnyCase_AndAnUnknownOneIsRefused()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient salma = await TeacherInRiyadhWithAChildInJeddahAsync(ahmed);
        AssertPortal(await MyPermissionsAsync(salma, "STAFF"), "staff", Both);
        AssertPortal(await MyPermissionsAsync(salma, "Guardian"), "guardian", Both);
        Assert.Equal(["RUH"], (await MyBranchesAsync(salma, "STAFF")).Select(GuardianBranchesTests.Code));
        Assert.Equal(["JED"], (await MyBranchesAsync(salma, "Guardian")).Select(GuardianBranchesTests.Code));

        foreach (string path in new[] { "branches", "permissions" })
        {
            foreach (string unknown in new[] { "parent", "1", "7", "staff,guardian" })
            {
                HttpResponseMessage refused = await salma.GetAsync(TestApi.Url($"{Me}/{path}?portal={unknown}"));
                Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
                Assert.Equal("validation.failed", await refused.CodeAsync());
            }
        }
    }

    [Fact]
    public async Task ADeactivatedStaffRole_DoesNotHoldTheStaffPortal_FromTheNextRequest()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient salma = await TeacherInRiyadhWithAChildInJeddahAsync(ahmed);
        AssertPortal(await MyPermissionsAsync(salma, "staff"), "staff", Both);

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post,
            $"/api/v1/identity/roles/{await Factory.RoleIdAsync("teacher")}/deactivate", null, HttpStatusCode.NoContent);

        AssertPortal(await MyPermissionsAsync(salma, "staff"), "guardian", ["guardian"]);
        Assert.Equal(["JED"], (await MyBranchesAsync(salma, "staff")).Select(GuardianBranchesTests.Code));
    }

    [Fact]
    public async Task TheActiveBranch_IsCheckedWithAllRoles_WhateverThePortal()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient salma = await TeacherInRiyadhWithAChildInJeddahAsync(ahmed);
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Jeddah);

        foreach (string? portal in new[] { null, "staff", "guardian" })
        {
            // The Parent role is given for the whole organization, so every active branch is accepted.
            foreach (Guid branch in new[] { Riyadh, Jeddah, Dammam })
            {
                salma.WorkIn(branch);
                Assert.Equal(branch, (await MyPermissionsAsync(salma, portal)).GetProperty("branchId").GetGuid());
            }

            await AssertBranchRefusedAsync(mohamed, portal);
        }

        // The teacher role does not cover the last one, so it gives nothing there.
        Assert.Empty(Codes(await MyPermissionsAsync(salma, "staff")));

        await GuardianBranchesTests.DeactivateAsync(ahmed, Riyadh);
        salma.WorkIn(Riyadh);
        foreach (string? portal in new[] { null, "staff", "guardian" })
        {
            await AssertBranchRefusedAsync(salma, portal);
        }
    }

    private async Task<HttpClient> TeacherInRiyadhWithAChildInJeddahAsync(HttpClient ahmed)
    {
        Guid salma = await CreateUserAsync(ahmed, "salma", "teacher", Riyadh);
        await GuardianBranchesTests.ChildOfAsync(ahmed, Jeddah, "1200000701", salma);
        return await SignInNewUserAsync("salma");
    }

    private static async Task AssertBranchRefusedAsync(HttpClient client, string? portal)
    {
        foreach (string path in new[] { "branches", "permissions" })
        {
            HttpResponseMessage refused = await client.GetAsync(TestApi.Url($"{Me}/{path}{Query(portal)}"));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("identity.scope.branch_not_accessible", await refused.CodeAsync());
        }
    }

    private static void AssertPortal(JsonElement permissions, string? portal, string[] portals)
    {
        Assert.Equal(portal, permissions.GetProperty("portal").GetString());
        Assert.Equal(portals, permissions.GetProperty("portals").EnumerateArray().Select(p => p.GetString()));
    }

    private async Task<string[]> PermissionsOfRoleAsync(string systemKey) =>
        [.. (await Factory.ScalarAsync<string[]>(
            "select array_agg(\"PermissionCode\") from identity.role_permissions where \"RoleId\" = @role",
            ("role", await Factory.RoleIdAsync(systemKey)))).Order(StringComparer.Ordinal)];

    private static async Task<JsonElement[]> MyBranchesAsync(HttpClient client, string? portal) =>
        [.. (await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Me}/branches{Query(portal)}", null, HttpStatusCode.OK)).EnumerateArray()];

    private static Task<JsonElement> MyPermissionsAsync(HttpClient client, string? portal) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Me}/permissions{Query(portal)}", null, HttpStatusCode.OK);

    private static string Query(string? portal) => portal is null ? string.Empty : $"?portal={portal}";

    private static string[] Codes(JsonElement permissions) =>
        [.. permissions.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!)];

    private static string[] Raw(JsonElement[] branches) => [.. branches.Select(b => b.GetRawText())];
}
