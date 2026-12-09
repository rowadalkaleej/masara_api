using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.Acceptance;

/// <summary>AC-002: an authorized administrator can create and manage user accounts.</summary>
public sealed class AC002_ManageUserAccountsTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task Ahmed_CreatesKhalid_WhoAcceptsTheInvitation_ThenAhmedEditsAndFindsHim()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid specialist = await Factory.RoleIdAsync("specialist");

        HttpResponseMessage created = await ahmed.PostAsJsonAsync(TestApi.Url("/api/v1/identity/users"), new
        {
            fullName = "Khalid Al-Dosari",
            email = "khalid@masara.test",
            assignments = new[] { new { roleId = specialist, branchId = (Guid?)Riyadh }, new { roleId = specialist, branchId = (Guid?)Dammam } },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Guid khalidId = (await created.ReadAsync<JsonElement>()).GetProperty("user").GetProperty("id").GetGuid();

        using HttpClient anonymous = Factory.CreateClient();
        string token = await Factory.Emails.WaitForTokenAsync("khalid@masara.test");
        Assert.Equal(HttpStatusCode.NoContent, (await anonymous.PostAsJsonAsync(
            TestApi.Url("/api/v1/identity/auth/reset-password"), new { token, newPassword = NewPassword })).StatusCode);
        using HttpClient khalid = await Factory.SignInAsync("khalid@masara.test", NewPassword);
        JsonElement branches = await (await khalid.GetAsync(TestApi.Url("/api/v1/identity/me/branches"))).ReadAsync<JsonElement>();
        Assert.Equal(["DMM", "RUH"], branches.EnumerateArray().Select(b => b.GetProperty("code").GetString()).Order());

        HttpResponseMessage edited = await ahmed.PutAsJsonAsync(TestApi.Url($"/api/v1/identity/users/{khalidId}"),
            new { fullName = "Khalid Al-Dosari", email = "khalid@masara.test", phoneNumber = "0501234567" });
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);

        JsonElement found = await (await ahmed.GetAsync(TestApi.Url($"/api/v1/identity/users?search=dosari&branchId={Dammam}"))).ReadAsync<JsonElement>();
        // Phones are stored in E.164 (students plan F2: the phone is a sign-in name).
        Assert.Equal("+966501234567", Assert.Single(found.GetProperty("items").EnumerateArray()).GetProperty("phoneNumber").GetString());
    }

    [Fact]
    public async Task Mohamed_WithoutUserPermissions_CannotCreateOrListUsers()
    {
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);

        Assert.Equal(HttpStatusCode.Forbidden, (await mohamed.GetAsync(TestApi.Url("/api/v1/identity/users"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mohamed.PostAsJsonAsync(TestApi.Url("/api/v1/identity/users"),
            new { fullName = "X", email = "x@masara.test", assignments = Array.Empty<object>() })).StatusCode);
    }
}
