using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>The branches of a guardian are those of the children they have access to, looked up on every call; whoever
/// also holds a staff role keeps the branches their roles give. All values are made up.</summary>
public sealed class GuardianBranchesTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Students = "/api/v1/students";
    private const string Identity = "/api/v1/identity";
    private const string GuardianEmail = "guardian@parents.test";
    internal const string GuardianPhone = "0505550701";

    [Fact]
    public async Task AGuardian_HasTheBranchOfTheirChild_AndNoOther()
    {
        using HttpClient ahmed = await AhmedAsync();
        await ChildOfNewGuardianAsync(ahmed, Jeddah);
        using HttpClient guardian = await GuardianAsync();

        JsonElement branch = Assert.Single(await MyBranchesAsync(guardian));
        Assert.Equal(Jeddah, branch.GetProperty("id").GetGuid());
        Assert.Equal(["parent"], RoleKeys(branch));
        Assert.True(await IsGuardianAsync(guardian));
    }

    [Fact]
    public async Task AGuardianOfChildrenInTwoBranches_HasThoseTwo()
    {
        using HttpClient ahmed = await AhmedAsync();
        (_, Guid guardianId) = await ChildOfNewGuardianAsync(ahmed, Riyadh);
        await ChildOfAsync(ahmed, Dammam, "1200000702", guardianId);
        using HttpClient guardian = await GuardianAsync();

        Assert.Equal(["DMM", "RUH"], await MyBranchCodesAsync(guardian));
    }

    [Fact]
    public async Task WhenTheBranchOfTheOnlyChildIsDeactivated_TheListIsEmpty_AndTheGuardianIsStillKnownAsOne()
    {
        using HttpClient ahmed = await AhmedAsync();
        await ChildOfNewGuardianAsync(ahmed, Riyadh);
        using HttpClient guardian = await GuardianAsync();
        string[] before = await PermissionsAsync(guardian);
        Assert.Contains("students.my_children.view", before);

        await DeactivateAsync(ahmed, Riyadh);

        Assert.Empty(await MyBranchesAsync(guardian));
        Assert.Equal(before, await PermissionsAsync(guardian));
        Assert.True(await IsGuardianAsync(guardian));
    }

    [Fact]
    public async Task OfAnActiveAndADeactivatedBranch_OnlyTheActiveOneIsListed()
    {
        using HttpClient ahmed = await AhmedAsync();
        (_, Guid guardianId) = await ChildOfNewGuardianAsync(ahmed, Riyadh);
        await ChildOfAsync(ahmed, Jeddah, "1200000702", guardianId);
        using HttpClient guardian = await GuardianAsync();

        await DeactivateAsync(ahmed, Riyadh);

        Assert.Equal(["JED"], await MyBranchCodesAsync(guardian));
    }

    [Fact]
    public async Task ATransfer_ShowsOnTheNextCall()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        (Guid child, _) = await ChildOfNewGuardianAsync(ahmed, Riyadh);
        using HttpClient guardian = await GuardianAsync();
        Assert.Equal(["RUH"], await MyBranchCodesAsync(guardian));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{child}/transfer",
            new { toBranchId = Jeddah, gradeId = school.G1, groupId = school.GroupJ }, HttpStatusCode.OK);

        Assert.Equal(["JED"], await MyBranchCodesAsync(guardian));
    }

    [Fact]
    public async Task ANewlyLinkedChild_ARemovedAccess_AndAChildWhoLeft_ShowOnTheNextCall()
    {
        using HttpClient ahmed = await AhmedAsync();
        (_, Guid guardianId) = await ChildOfNewGuardianAsync(ahmed, Riyadh);
        using HttpClient guardian = await GuardianAsync();
        Assert.Equal(["RUH"], await MyBranchCodesAsync(guardian));

        // The second and third children have another guardian with access, so this one's can be removed.
        Guid saudi = await StudentFileTests.SaudiAsync(ahmed);
        Guid inJeddah = (await StudentFileTests.RegisterWithGuardianAsync(ahmed, Jeddah, saudi, "1200000702", "فهد")).GetProperty("id").GetGuid();
        await LinkAsync(ahmed, inJeddah, guardianId);
        Assert.Equal(["JED", "RUH"], await MyBranchCodesAsync(guardian));
        Guid inDammam = (await StudentFileTests.RegisterWithGuardianAsync(ahmed, Dammam, saudi, "1200000703", "سعد")).GetProperty("id").GetGuid();
        await LinkAsync(ahmed, inDammam, guardianId);
        Assert.Equal(["DMM", "JED", "RUH"], await MyBranchCodesAsync(guardian));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"{Students}/{inJeddah}/parents/{guardianId}",
            new { link = new { relation = "Father", hasAccess = false } }, HttpStatusCode.OK);
        Assert.Equal(["DMM", "RUH"], await MyBranchCodesAsync(guardian));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"{Students}/{inDammam}/status", new { status = "Withdrawn" }, HttpStatusCode.OK);
        Assert.Equal(["RUH"], await MyBranchCodesAsync(guardian));
    }

    [Fact]
    public async Task AStaffMemberWhoIsAlsoAGuardian_KeepsTheBranchesOfTheirRoles()
    {
        using HttpClient ahmed = await AhmedAsync();
        await ChildOfAsync(ahmed, Riyadh, "1200000701", await Factory.UserIdAsync(ApiFactory.Mohamed));
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);

        // The Parent role is given for the whole organization, so it adds Jeddah to the two of the staff role.
        JsonElement[] branches = await MyBranchesAsync(mohamed);
        Assert.Equal(["DMM", "JED", "RUH"], branches.Select(Code));
        Assert.Equal(["parent"], RoleKeys(branches[1]));
        Assert.All([branches[0], branches[2]], b => Assert.Equal(2, RoleKeys(b).Length));
        Assert.True(await IsGuardianAsync(mohamed));
    }

    [Fact]
    public async Task ADeactivatedStaffRole_DoesNotCount()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid salma = await CreateUserAsync(ahmed, "salma", "teacher", Riyadh);
        await ChildOfAsync(ahmed, Jeddah, "1200000701", salma);
        using HttpClient client = await SignInNewUserAsync("salma");
        Assert.Equal(["DMM", "JED", "RUH"], await MyBranchCodesAsync(client));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Identity}/roles/{await Factory.RoleIdAsync("teacher")}/deactivate", null, HttpStatusCode.NoContent);

        Assert.Equal(["JED"], await MyBranchCodesAsync(client));
        Assert.True(await IsGuardianAsync(client));
    }

    [Fact]
    public async Task StaffAndAdministrators_WhoAreNotGuardians_KeepTheirBranches()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient admin = await AdminAsync();
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        Assert.Equal(["DMM", "RUH"], await MyBranchCodesAsync(mohamed));
        await DeactivateAsync(ahmed, Dammam);

        Assert.Equal(["RUH"], await MyBranchCodesAsync(mohamed));
        foreach (HttpClient administrator in new[] { ahmed, admin })
        {
            Assert.Equal(["DMM", "JED", "RUH"], await MyBranchCodesAsync(administrator));
            Assert.Contains("students.my_children.view", await PermissionsAsync(administrator));
        }

        foreach (HttpClient client in new[] { mohamed, ahmed, admin })
        {
            Assert.False(await IsGuardianAsync(client));
        }
    }

    /// <summary>Registers a student in the branch with a new guardian, who signs in with <see cref="GuardianAsync"/>.</summary>
    internal static async Task<(Guid Child, Guid Guardian)> ChildOfNewGuardianAsync(HttpClient client, Guid branchId)
    {
        Guid child = await RegisterAsync(client, branchId, "1200000701");
        JsonElement link = await FamilyTests.AddGuardianAsync(client, child,
            new { parent = FamilyTests.Father("1000000701", GuardianPhone, GuardianEmail), link = new { relation = "Father", hasAccess = true } });
        return (child, link.GetProperty("userId").GetGuid());
    }

    /// <summary>Registers a student in the branch with an existing user as the guardian.</summary>
    internal static async Task ChildOfAsync(HttpClient client, Guid branchId, string idNumber, Guid guardianId) =>
        await LinkAsync(client, await RegisterAsync(client, branchId, idNumber), guardianId);

    private static async Task<Guid> RegisterAsync(HttpClient client, Guid branchId, string idNumber) =>
        (await StudentFileTests.RegisterAsync(client, branchId, StudentFileTests.Student(await StudentFileTests.SaudiAsync(client), idNumber)))
            .GetProperty("id").GetGuid();

    private static Task LinkAsync(HttpClient client, Guid studentId, Guid guardianId) =>
        FamilyTests.AddGuardianAsync(client, studentId, new { userId = guardianId, link = new { relation = "Father", hasAccess = true } });

    internal static Task DeactivateAsync(HttpClient client, Guid branchId) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"/api/v1/organization/branches/{branchId}/deactivate", null, HttpStatusCode.OK);

    private Task<HttpClient> GuardianAsync() => SignInGuardianAsync(Factory);

    /// <summary>The guardian signs in with a code sent to their phone.</summary>
    internal static async Task<HttpClient> SignInGuardianAsync(ApiFactory factory)
    {
        HttpClient client = factory.CreateClient();
        await SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Identity}/auth/login/phone/code", new { phone = GuardianPhone }, HttpStatusCode.Accepted);
        string code = await factory.Console.WaitForCodeAsync(GuardianPhone[^2..]);
        JsonElement session = await SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Identity}/auth/login/phone/verify",
            new { phone = GuardianPhone, code }, HttpStatusCode.OK);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("accessToken").GetString());
        return client;
    }

    private static async Task<JsonElement[]> MyBranchesAsync(HttpClient client) =>
        [.. (await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Identity}/me/branches", null, HttpStatusCode.OK)).EnumerateArray()];

    private static async Task<string[]> MyBranchCodesAsync(HttpClient client) => [.. (await MyBranchesAsync(client)).Select(Code)];

    private static async Task<bool> IsGuardianAsync(HttpClient client) =>
        (await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Identity}/me/permissions", null, HttpStatusCode.OK)).GetProperty("isGuardian").GetBoolean();

    internal static string Code(JsonElement branch) => branch.GetProperty("code").GetString()!;

    internal static string[] RoleKeys(JsonElement branch) =>
        [.. branch.GetProperty("roles").EnumerateArray().Select(r => r.GetProperty("systemKey").GetString()!)];
}
