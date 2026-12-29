using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

namespace Integration.Tests.Identity;

/// <summary>The account of a guardian whose appointment as Supervisor waits. For who may change, deactivate or erase it, it is an account of the
/// staff. The guardian has nothing of the role yet, and nothing less than before: <see cref="ClosedGuardianPortalTests"/> has what they see.
/// Sara is the Branch Manager of Riyadh.</summary>
public sealed class WaitingGuardianTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Students = "/api/v1/students";
    private const string Appointments = "/api/v1/identity/supervisor-appointments";

    [Fact]
    public async Task WhileItWaits_EmailPhoneAndId_AreChangedOnTheUsersPageAlone()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        (Guid child, Guid father) = await GuardianAsync(ahmed, "1700000601");
        string page = $"{Students}/{child}/parents/{father}";
        object link = new { relation = "Father", hasAccess = true, isPrimary = true };
        object change = new { parent = FamilyTests.Father("1000000611", "0505550611", "changed@parents.test"), link };
        string find = $"{Students}/branches/{Riyadh}/parents/find?email=g1700000601@parents.test";
        Assert.False((await SchoolWorld.SendAsync(sara, HttpMethod.Get, find, null, HttpStatusCode.OK)).GetProperty("isStaff").GetBoolean());
        Guid appointment = await AppointedAsync(ahmed, father);

        await AssertRefusedAsync(HttpStatusCode.Conflict, "identity.parents.staff_account", sara.PutAsJsonAsync(TestApi.Url(page), change));

        // The form of the guardian learns it too. The link itself is still changed there.
        JsonElement found = await SchoolWorld.SendAsync(sara, HttpMethod.Get, find, null, HttpStatusCode.OK);
        Assert.True(found.GetProperty("isStaff").GetBoolean());
        Assert.Equal(JsonValueKind.Null, found.GetProperty("nationalId").ValueKind);
        await SchoolWorld.SendAsync(sara, HttpMethod.Put, page, new { link }, HttpStatusCode.OK);

        await SchoolWorld.SendAsync(sara, HttpMethod.Post, $"{Appointments}/{appointment}/decline", new { reason = "لدينا مشرف" }, HttpStatusCode.NoContent);
        JsonElement changed = (await SchoolWorld.SendAsync(sara, HttpMethod.Put, page, change, HttpStatusCode.OK)).GetProperty("parent");
        Assert.Equal("changed@parents.test", changed.GetProperty("email").GetString());
        Assert.False(changed.GetProperty("isStaff").GetBoolean());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheirLastChildLeaves_TheAccountIsDeactivated_UnlessAnAppointmentWaits(bool waits)
    {
        using HttpClient ahmed = await AhmedAsync();
        (Guid child, Guid father) = await GuardianAsync(ahmed, "1700000602");
        if (waits)
        {
            await AppointedAsync(ahmed, father);
        }

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"{Students}/{child}/status", new { status = "Withdrawn" }, HttpStatusCode.OK);

        Assert.Equal(waits, await Factory.ScalarAsync<bool>("select \"IsActive\" from identity.users where \"Id\" = @id", ("id", father)));
        Assert.Equal(0L, await Factory.ScalarAsync<long>("select count(*) from identity.user_role_assignments where \"UserId\" = @id", ("id", father)));
    }

    private async Task<(Guid Child, Guid Father)> GuardianAsync(HttpClient ahmed, string idNumber)
    {
        JsonElement student = await StudentFileTests.RegisterWithGuardianAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), idNumber);
        Guid child = student.GetProperty("id").GetGuid();
        return (child, await Factory.ScalarAsync<Guid>("select \"UserId\" from students.student_guardians where \"StudentId\" = @id", ("id", child)));
    }

    private async Task<Guid> AppointedAsync(HttpClient ahmed, Guid userId)
    {
        HttpResponseMessage response = await AppointAsync(ahmed, userId, await Factory.RoleIdAsync("branch_special_education_supervisor"), Riyadh);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.ReadAsync<JsonElement>()).GetProperty("id").GetGuid();
    }
}
