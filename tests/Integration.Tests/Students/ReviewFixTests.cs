using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>The fixes from the whole-app review of 2026-12-10 (C1, H1, M1, M2). All values are made up.</summary>
public sealed class ReviewFixTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Students = "/api/v1/students";

    private Task<Guid> UserIdAsync(string email) =>
        Factory.ScalarAsync<Guid>("select \"Id\" from identity.users where \"Email\" = @e", ("e", email));

    [Fact]
    public async Task C1_AStaffAccount_CannotBeChangedOrReadThroughAGuardianLink()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        Guid student = (await StudentFileTests.RegisterAsync(sara, Riyadh, StudentFileTests.Student(saudi, "1200000201"))).GetProperty("id").GetGuid();
        Guid ahmed = await UserIdAsync(ApiFactory.Ahmed);

        // Linking a staff member as a guardian is allowed (a teacher can be a parent), but the link shows no ID or
        // personal fields and cannot change the account.
        JsonElement linked = await FamilyTests.AddGuardianAsync(sara, student, new { userId = ahmed, link = new { relation = "Father", hasAccess = true } });
        Assert.True(linked.GetProperty("parent").GetProperty("isStaff").GetBoolean());
        Assert.Equal(JsonValueKind.Null, linked.GetProperty("parent").GetProperty("nationalId").ValueKind);

        HttpResponseMessage takeover = await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{student}/parents/{ahmed}"), new
        {
            parent = new { email = "someone-else@parents.test", phone = "0505550201" },
            link = new { relation = "Father", hasAccess = true, isPrimary = true },
        });
        Assert.Equal(HttpStatusCode.Conflict, takeover.StatusCode);
        Assert.Equal("identity.parents.staff_account", await takeover.CodeAsync());
        Assert.Equal(ApiFactory.Ahmed, await Factory.ScalarAsync<string>("select \"Email\" from identity.users where \"Id\" = @id", ("id", ahmed)));

        // The link itself can still be edited without the account fields.
        HttpResponseMessage link = await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{student}/parents/{ahmed}"),
            new { link = new { relation = "Father", hasAccess = true, isPrimary = true, isEmergencyContact = true } });
        Assert.Equal(HttpStatusCode.OK, link.StatusCode);

        JsonElement found = await (await sara.GetAsync(TestApi.Url($"{Students}/branches/{Riyadh}/parents/find?email={ApiFactory.Ahmed}"))).ReadAsync<JsonElement>();
        Assert.True(found.GetProperty("isStaff").GetBoolean());
        Assert.Equal(JsonValueKind.Null, found.GetProperty("nationalId").ValueKind);
    }

    [Fact]
    public async Task H1_AFailedRegistration_LeavesNoParentAccountBehind()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        object parent = FamilyTests.Father("1000000202", "0505550202", "h1@parents.test");
        HttpResponseMessage register = await sara.PostAsJsonAsync(TestApi.Url(Students), new
        {
            branchId = Riyadh,
            status = "Active",
            student = StudentFileTests.Student(saudi, "1200000202"),
            guardians = new object[]
            {
                new { parent, link = new { relation = "Father", isPrimary = true } },
                new { parent, link = new { relation = "Father" } },
            },
        });
        Assert.Equal(HttpStatusCode.Conflict, register.StatusCode);
        Assert.Equal("students.parents.already_linked", await register.CodeAsync());
        Assert.Equal(0L, await Factory.ScalarAsync<long>("select count(*) from identity.users where \"Email\" = 'h1@parents.test'"));
        Assert.Equal(0L, await Factory.ScalarAsync<long>("select count(*) from students.students where \"IdNumber\" = '1200000202'"));
    }

    [Fact]
    public async Task M1_AParentAnAdministratorDeactivated_StaysDeactivated()
    {
        using HttpClient sara = await SaraAsync();
        using HttpClient ahmed = await AhmedAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        Guid student = (await StudentFileTests.RegisterAsync(sara, Riyadh, StudentFileTests.Student(saudi, "1200000203"))).GetProperty("id").GetGuid();
        JsonElement father = await FamilyTests.AddGuardianAsync(sara, student,
            new { parent = FamilyTests.Father("1000000203", "0505550203", "m1@parents.test"), link = new { relation = "Father", hasAccess = true } });
        Guid fatherId = father.GetProperty("userId").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.PostAsync(TestApi.Url($"/api/v1/identity/users/{fatherId}/deactivate"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{student}/parents/{fatherId}"),
            new { link = new { relation = "Father", hasAccess = true, isPrimary = true } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{student}/status"), new { status = "Active" })).StatusCode);

        Assert.False(await Factory.ScalarAsync<bool>("select \"IsActive\" from identity.users where \"Id\" = @id", ("id", fatherId)));
    }

    [Fact]
    public async Task M2_AParentSeesOnlyTheNameAndRelation_OfOtherGuardians()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        Guid student = (await StudentFileTests.RegisterAsync(sara, Riyadh, StudentFileTests.Student(saudi, "1200000204"))).GetProperty("id").GetGuid();
        await FamilyTests.AddGuardianAsync(sara, student,
            new { parent = FamilyTests.Father("1000000204", "0505550204", "m2f@parents.test"), link = new { relation = "Father", hasAccess = true } });
        await FamilyTests.AddGuardianAsync(sara, student, new
        {
            parent = new { email = "m2m@parents.test", phone = "0505550205", nationalId = "1000000205", person = new { firstNameAr = "نورة", familyNameAr = "التجريبي" } },
            link = new { relation = "Mother", hasAccess = false },
        });

        string token = await Factory.Emails.WaitForTokenAsync("m2f@parents.test");
        HttpClient anonymous = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.NoContent, (await anonymous.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/reset-password"),
            new { token, newPassword = NewPassword })).StatusCode);
        JsonElement login = await (await anonymous.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/login/phone"),
            new { phone = "0505550204", password = NewPassword })).ReadAsync<JsonElement>();
        using HttpClient father = Factory.CreateClient();
        father.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());

        JsonElement details = await (await father.GetAsync(TestApi.Url($"{Students}/my-children/{student}"))).ReadAsync<JsonElement>();
        JsonElement mother = details.GetProperty("guardians").EnumerateArray().Single(g => g.GetProperty("relation").GetString() == "Mother");
        Assert.Equal("نورة التجريبي", mother.GetProperty("parent").GetProperty("fullName").GetString());
        Assert.Equal(JsonValueKind.Null, mother.GetProperty("parent").GetProperty("nationalId").ValueKind);
        Assert.Equal(JsonValueKind.Null, mother.GetProperty("parent").GetProperty("phone").ValueKind);
        Assert.Equal(string.Empty, mother.GetProperty("parent").GetProperty("email").GetString());

        // His own entry keeps his details.
        JsonElement self = details.GetProperty("guardians").EnumerateArray().Single(g => g.GetProperty("relation").GetString() == "Father");
        Assert.Equal("+966505550204", self.GetProperty("parent").GetProperty("phone").GetString());
    }
}
