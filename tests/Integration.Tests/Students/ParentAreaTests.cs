using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>Students plan ST4: parents sign in with their phone (F3, G5), edit their own contact (S7), see only
/// their own children (S7) and lose the sign-in once every child has left (R1 placeholder). All values are made up.</summary>
public sealed class ParentAreaTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Students = "/api/v1/students";
    private const string FatherPassword = "Father#2026-pass";

    private async Task<HttpResponseMessage> PhoneLoginAsync(string phone, string password)
    {
        HttpClient client = Factory.CreateClient();
        return await client.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/login/phone"), new { phone, password });
    }

    /// <summary>The father sets his password from the invitation, then signs in with his phone.</summary>
    private async Task<HttpClient> FatherAsync(string email, string phone)
    {
        string token = await Factory.Emails.WaitForTokenAsync(email);
        HttpClient anonymous = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.NoContent, (await anonymous.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/reset-password"),
            new { token, newPassword = FatherPassword })).StatusCode);

        HttpResponseMessage login = await PhoneLoginAsync(phone, FatherPassword);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        JsonElement body = await login.ReadAsync<JsonElement>();
        HttpClient client = Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("accessToken").GetString());
        return client;
    }

    /// <summary>The year is completed and no other one has started (masara_docs, issue 235).</summary>
    [Fact]
    public async Task BetweenTwoYears_TheParentSignsIn_AndSeesTheLastGrade()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid child = (await StudentFileTests.RegisterAsync(ahmed, Riyadh, StudentFileTests.Student(await StudentFileTests.SaudiAsync(ahmed), "1200000109"))).GetProperty("id").GetGuid();
        await FamilyTests.AddGuardianAsync(ahmed, child,
            new { parent = FamilyTests.Father("1000000109", "0505550109", "p9@parents.test"), link = new { relation = "Father", hasAccess = true } });
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{child}/enrolments",
            new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupA }, HttpStatusCode.Created);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/education/academic-years/{w.Year}/complete", new { }, HttpStatusCode.OK);
        await Factory.ProcessOutboxAsync();

        using HttpClient parent = await FatherAsync("p9@parents.test", "0505550109");
        JsonElement seen = (await parent.GetFromJsonAsync<JsonElement>(TestApi.Url($"{Students}/my-children"))).EnumerateArray().Single();

        Assert.Equal((child, "1A"), (seen.GetProperty("studentId").GetGuid(), seen.GetProperty("groupNameEn").GetString()));
    }

    [Fact]
    public async Task ParentSignsInByPhone_AndSeesOnlyOwnChildren()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        Guid first = (await StudentFileTests.RegisterAsync(sara, Riyadh, StudentFileTests.Student(saudi, "1200000101"))).GetProperty("id").GetGuid();
        Guid second = (await StudentFileTests.RegisterAsync(sara, Riyadh, StudentFileTests.Student(saudi, "1200000102", "فهد"))).GetProperty("id").GetGuid();
        Guid other = (await StudentFileTests.RegisterAsync(sara, Riyadh, StudentFileTests.Student(saudi, "1200000103", "سعد"))).GetProperty("id").GetGuid();

        JsonElement father = await FamilyTests.AddGuardianAsync(sara, first,
            new { parent = FamilyTests.Father("1000000101", "0505550101", "p1@parents.test"), link = new { relation = "Father", hasAccess = true } });
        Guid fatherId = father.GetProperty("userId").GetGuid();
        await FamilyTests.AddGuardianAsync(sara, second, new { userId = fatherId, link = new { relation = "Father", hasAccess = true } });

        // Any written form of the phone signs in; a wrong password does not.
        using HttpClient parent = await FatherAsync("p1@parents.test", "0505550101");
        Assert.Equal(HttpStatusCode.OK, (await PhoneLoginAsync("+966 50 555 0101", FatherPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PhoneLoginAsync("0505550101", "Wrong#2026-pass")).StatusCode);

        JsonElement children = await (await parent.GetAsync(TestApi.Url($"{Students}/my-children"))).ReadAsync<JsonElement>();
        Assert.Equal(new[] { first, second }.Order(), children.EnumerateArray().Select(c => c.GetProperty("studentId").GetGuid()).Order());

        JsonElement details = await (await parent.GetAsync(TestApi.Url($"{Students}/my-children/{first}"))).ReadAsync<JsonElement>();
        Assert.Equal(first, details.GetProperty("student").GetProperty("id").GetGuid());
        Assert.Equal(second, details.GetProperty("siblings").EnumerateArray().Single().GetProperty("studentId").GetGuid());
        Assert.Equal(fatherId, details.GetProperty("guardians").EnumerateArray().Single().GetProperty("userId").GetGuid());

        // Another family's child, and the staff routes, answer as if they did not exist.
        Assert.Equal(HttpStatusCode.NotFound, (await parent.GetAsync(TestApi.Url($"{Students}/my-children/{other}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await parent.GetAsync(TestApi.Url($"{Students}/my-children/{other}/photo"))).StatusCode);
        Assert.Contains((await parent.GetAsync(TestApi.Url($"{Students}/{other}"))).StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });

        // The parent edits his own contact but not his phone.
        HttpResponseMessage contact = await parent.PutAsJsonAsync(TestApi.Url("/api/v1/identity/me/contact"),
            new { homePhone = "0115550101", address = new { city = "الرياض", district = "النخيل" } });
        Assert.Equal(HttpStatusCode.OK, contact.StatusCode);
        JsonElement mine = await (await parent.GetAsync(TestApi.Url("/api/v1/identity/me/contact"))).ReadAsync<JsonElement>();
        Assert.Equal("0115550101", mine.GetProperty("homePhone").GetString());
        Assert.Equal("الرياض", mine.GetProperty("address").GetProperty("city").GetString());
        Assert.Equal("+966505550101", mine.GetProperty("phone").GetString());
    }

    [Fact]
    public async Task ParentRole_CannotBeGivenByHand()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid parentRole = await Factory.ScalarAsync<Guid>("select \"Id\" from identity.roles where \"SystemKey\" = 'parent'");
        Guid mohamed = await Factory.ScalarAsync<Guid>("select \"Id\" from identity.users where \"Email\" = @e", ("e", ApiFactory.Mohamed));
        HttpResponseMessage assign = await ahmed.PostAsJsonAsync(TestApi.Url($"/api/v1/identity/users/{mohamed}/access"), new { roleId = parentRole });
        Assert.Equal(HttpStatusCode.Conflict, assign.StatusCode);
        Assert.Equal("identity.roles.system_managed", await assign.CodeAsync());
    }

    [Fact]
    public async Task SignInEnds_WhenEveryChildHasLeft()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        Guid student = (await StudentFileTests.RegisterAsync(sara, Riyadh, StudentFileTests.Student(saudi, "1200000104"))).GetProperty("id").GetGuid();
        JsonElement father = await FamilyTests.AddGuardianAsync(sara, student,
            new { parent = FamilyTests.Father("1000000104", "0505550104", "p4@parents.test"), link = new { relation = "Father", hasAccess = true } });
        Guid fatherId = father.GetProperty("userId").GetGuid();
        using HttpClient parent = await FatherAsync("p4@parents.test", "0505550104");

        Assert.Equal(HttpStatusCode.OK, (await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{student}/status"), new { status = "Withdrawn" })).StatusCode);
        Assert.False(await Factory.ScalarAsync<bool>("select \"IsActive\" from identity.users where \"Id\" = @id", ("id", fatherId)));
        Assert.NotEqual(HttpStatusCode.OK, (await PhoneLoginAsync("0505550104", FatherPassword)).StatusCode);

        // The child comes back: the sign-in returns.
        Assert.Equal(HttpStatusCode.OK, (await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{student}/status"), new { status = "Active" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PhoneLoginAsync("0505550104", FatherPassword)).StatusCode);
    }
}
