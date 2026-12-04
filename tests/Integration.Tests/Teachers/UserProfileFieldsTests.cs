using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Teachers;

/// <summary>Teachers plan T1: profile fields every person shares, whatever their role, and the teaching codes.</summary>
public sealed class UserProfileFieldsTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Users = "/api/v1/identity/users";

    [Fact]
    public async Task AnyUserHasTheSharedProfileFields_AndTheEmployeeCodeIsUnique()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid sara = await Factory.UserIdAsync(ApiFactory.Sara);

        HttpResponseMessage update = await ahmed.PutAsJsonAsync(TestApi.Url($"{Users}/{sara}"), new
        {
            fullName = "سارة أحمد",
            email = ApiFactory.Sara,
            profile = new
            {
                fullNameEn = "Sara Ahmed", gender = "Female", employeeCode = "emp-001", nationalId = "1234567890",
                jobTitle = "معلمة", qualification = "B.Ed.", hireDate = "2020-09-01",
            },
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        JsonElement profile = (await update.ReadAsync<JsonElement>()).GetProperty("profile");
        Assert.Equal("Sara Ahmed", profile.GetProperty("fullNameEn").GetString());
        Assert.Equal("Female", profile.GetProperty("gender").GetString());
        Assert.Equal("EMP-001", profile.GetProperty("employeeCode").GetString());
        Assert.Equal("2020-09-01", profile.GetProperty("hireDate").GetString());

        // The national id never reaches the audit log.
        string? audited = await Factory.ScalarAsync<string?>(
            "select new_values::text from shared.audit_logs where entity_name = 'ApplicationUser' and entity_id = @id and new_values::text like '%NationalId%' order by timestamp desc limit 1",
            ("id", sara.ToString()));
        Assert.NotNull(audited);
        Assert.DoesNotContain("1234567890", audited);

        // A second user cannot take the same employee code (case-insensitive).
        HttpResponseMessage clash = await ahmed.PostAsJsonAsync(TestApi.Url(Users), new
        {
            fullName = "نورة", email = "noura@demo.masara.local", sendInvitation = false,
            assignments = new[] { new { roleId = await Factory.RoleIdAsync("teacher"), branchId = Riyadh } },
            profile = new { employeeCode = "EMP-001" },
        });
        Assert.Equal(HttpStatusCode.Conflict, clash.StatusCode);
        Assert.Equal("identity.users.employee_code_taken", await clash.CodeAsync());

        // Search finds the user by English name and by employee code.
        JsonElement found = await (await ahmed.GetAsync(TestApi.Url($"{Users}?search=emp-001"))).ReadAsync<JsonElement>();
        Assert.Equal("Sara Ahmed", found.GetProperty("items").EnumerateArray().Single().GetProperty("fullNameEn").GetString());

        // Invalid gender and code are refused.
        HttpResponseMessage invalid = await ahmed.PutAsJsonAsync(TestApi.Url($"{Users}/{sara}"), new
        {
            fullName = "سارة", email = ApiFactory.Sara, profile = new { gender = "Other", employeeCode = "bad code" },
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task UsersEditTheirOwnEnglishName_AndAnUpdateWithoutProfileKeepsIt()
    {
        using HttpClient sara = await SaraAsync();
        HttpResponseMessage me = await sara.PutAsJsonAsync(TestApi.Url("/api/v1/identity/me"), new { fullName = "سارة", fullNameEn = "Sara" });
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal("Sara", (await me.ReadAsync<JsonElement>()).GetProperty("fullNameEn").GetString());

        using HttpClient ahmed = await AhmedAsync();
        Guid saraId = await Factory.UserIdAsync(ApiFactory.Sara);
        HttpResponseMessage update = await ahmed.PutAsJsonAsync(TestApi.Url($"{Users}/{saraId}"), new { fullName = "سارة", email = ApiFactory.Sara });
        Assert.Equal("Sara", (await update.ReadAsync<JsonElement>()).GetProperty("profile").GetProperty("fullNameEn").GetString());
    }

    [Fact]
    public async Task TeachersAreAssignable_ManagersPlanTeaching_AndTheCoordinatorRoleExists()
    {
        using HttpClient sara = await SaraAsync();
        string[] inRiyadh = await PermissionsAsync(sara);
        Assert.Contains("education.assignments.manage", inRiyadh);
        Assert.DoesNotContain("education.teaching.assignable", inRiyadh);

        sara.WorkIn(Jeddah);
        string[] inJeddah = await PermissionsAsync(sara);
        Assert.Contains("education.teaching.assignable", inJeddah);
        Assert.Contains("education.assignments.view_assigned", inJeddah);
        Assert.DoesNotContain("education.assignments.view", inJeddah);

        Guid coordinator = await Factory.RoleIdAsync("academic_coordinator");
        using HttpClient ahmed = await AhmedAsync();
        JsonElement role = await (await ahmed.GetAsync(TestApi.Url($"/api/v1/identity/roles/{coordinator}"))).ReadAsync<JsonElement>();
        string json = role.ToString();
        Assert.Contains("education.assignments.manage", json);
        Assert.DoesNotContain("identity.users.create", json);
    }
}
