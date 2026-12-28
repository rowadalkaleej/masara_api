using System.Net;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

namespace Integration.Tests.Teachers;

/// <summary>The teachers and specialists of a branch with no Specialization set: how many, on the home page of its Academic Coordinator,
/// and who they are, in the list it opens. Mohamed is the one specialist in Riyadh at first. There is no academic year unless a
/// test makes one.</summary>
public sealed class StaffWithoutSpecializationTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Api = "/api/v1/education";
    private const string Coordinator = "academic_coordinator";

    private static string ListOf(Guid branch) => $"{Api}/branches/{branch}/staff-without-specialization";

    private static async Task<JsonElement[]> ListAsync(HttpClient client, Guid branch) =>
        [.. (await SchoolWorld.SendAsync(client, HttpMethod.Get, ListOf(branch), null, HttpStatusCode.OK)).EnumerateArray()];

    private static async Task<(Guid, int)[]> CountsAsync(HttpClient client) =>
        [.. (await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Api}/home", null, HttpStatusCode.OK)).GetProperty("withoutSpecialization").EnumerateArray()
            .Select(b => (b.GetProperty("branchId").GetGuid(), b.GetProperty("count").GetInt32()))];

    private static async Task<Guid> SpecializationAsync(HttpClient client) =>
        (await SchoolWorld.SendAsync(client, HttpMethod.Post, "/api/v1/catalog/specializations", new { code = "SPEECH", nameAr = "نطق", nameEn = "Speech" },
            HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private static string? Name(JsonElement person) => person.GetProperty("fullName").GetString();

    [Fact]
    public async Task TheCoordinator_SeesHowMany_AndTheListOfThem_UntilEachHasOne()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid speech = await SpecializationAsync(ahmed);
        Guid mohamed = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Guid tariq = await CreateUserAsync(ahmed, "tariq", "teacher", Riyadh);
        using HttpClient nora = await StaffAsync(ahmed, "nora", Coordinator, Riyadh);

        Assert.Equal([(Riyadh, 2)], await CountsAsync(nora));
        JsonElement[] list = await ListAsync(nora, Riyadh);
        Assert.Equal([("Mohamed Al-Otaibi", mohamed, true), ("tariq", tariq, false)],
            list.Select(p => (Name(p), p.GetProperty("userId").GetGuid(), p.GetProperty("isSpecialist").GetBoolean())));
        Assert.Equal(["userId", "fullName", "fullNameEn", "employeeCode", "isSpecialist"], list[0].EnumerateObject().Select(p => p.Name));

        // Each is set where the coordinator sets it today.
        await SchoolWorld.SendAsync(nora, HttpMethod.Put, $"{Api}/branches/{Riyadh}/specialists/{mohamed}/specializations",
            new { specializationIds = new[] { speech } }, HttpStatusCode.OK);
        Assert.Equal([(Riyadh, 1)], await CountsAsync(nora));
        Assert.Equal(["tariq"], (await ListAsync(nora, Riyadh)).Select(Name));

        await SchoolWorld.SendAsync(nora, HttpMethod.Put, $"{Api}/branches/{Riyadh}/teachers/{tariq}/specialization",
            new { specializationIds = new[] { speech } }, HttpStatusCode.OK);
        Assert.Empty(await CountsAsync(nora));
        Assert.Empty(await ListAsync(nora, Riyadh));
    }

    [Fact]
    public async Task SomeoneWithBothRoles_CountsOnce_AndWhoeverIsDeactivatedOrOfAnotherBranch_NotAtAll()
    {
        using HttpClient ahmed = await AhmedAsync();
        Assert.Equal(HttpStatusCode.Created,
            (await AssignAsync(ahmed, await Factory.UserIdAsync(ApiFactory.Mohamed), await Factory.RoleIdAsync("teacher"), Riyadh)).StatusCode);
        Guid gone = await CreateUserAsync(ahmed, "gone", "teacher", Riyadh);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/identity/users/{gone}/deactivate", null, HttpStatusCode.NoContent);
        await CreateUserAsync(ahmed, "jeddahs", "teacher", Jeddah);
        using HttpClient nora = await StaffAsync(ahmed, "nora", Coordinator, Riyadh);

        Assert.Equal([(Riyadh, 1)], await CountsAsync(nora));
        Assert.True(Assert.Single(await ListAsync(nora, Riyadh)).GetProperty("isSpecialist").GetBoolean());
    }

    [Fact]
    public async Task SubjectsAndGrades_AreNoSpecialization()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        using HttpClient nora = await StaffAsync(ahmed, "nora", Coordinator, Riyadh);

        Assert.Contains(school.Noura, (await ListAsync(nora, Riyadh)).Select(p => p.GetProperty("userId").GetGuid()));
        Assert.Equal([(Riyadh, 2)], await CountsAsync(nora));
    }

    [Fact]
    public async Task ACoordinatorOfSeveralBranches_HasACountForEach()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "tariq", "teacher", Riyadh);
        await CreateUserAsync(ahmed, "nora", Coordinator, Riyadh, Dammam);
        using HttpClient nora = await SignInNewUserAsync("nora", Riyadh);

        Assert.Equal(new[] { (Riyadh, 2), (Dammam, 1) }.Order(), (await CountsAsync(nora)).Order());
    }

    [Fact]
    public async Task NoOtherRoleHasTheCount_AndTheListIsForWhoeverReadsTheTeachersOfTheBranch()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient admin = await AdminAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient teacher = await StaffAsync(ahmed, "tariq", "teacher", Riyadh);
        using HttpClient supervisor = await StaffAsync(ahmed, "huda", "branch_special_education_supervisor", Riyadh);
        using HttpClient head = await StaffAsync(ahmed, "layla", "special_education_supervisor");
        using HttpClient staff = await StaffAsync(ahmed, "staff", "administrative_staff", Riyadh);
        foreach (HttpClient other in new[] { ahmed, admin, sara, teacher, supervisor, head, staff })
        {
            Assert.Empty(await CountsAsync(other));
        }

        Assert.Equal(2, (await ListAsync(sara, Riyadh)).Length);
        await SchoolWorld.SendAsync(teacher, HttpMethod.Get, ListOf(Riyadh), null, HttpStatusCode.Forbidden);
        using HttpClient yara = await StaffAsync(ahmed, "yara", Coordinator, Jeddah);
        await AssertRefusedAsync(HttpStatusCode.NotFound, "common.not_found", yara.GetAsync(TestApi.Url(ListOf(Riyadh))));
        Assert.DoesNotContain(Riyadh, (await CountsAsync(yara)).Select(c => c.Item1));
    }
}
