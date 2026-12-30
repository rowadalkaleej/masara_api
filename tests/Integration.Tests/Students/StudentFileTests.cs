using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>Students plan ST1: the student file (personal data, previous schools, photo) and the shared lists.
/// The values are made up; none come from a real student file.</summary>
public sealed class StudentFileTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Students = "/api/v1/students";

    private static readonly byte[] Png =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4, 0x89,
    ];

    internal static async Task<Guid> SaudiAsync(HttpClient client)
    {
        JsonElement list = await (await client.GetAsync(TestApi.Url($"{Students}/lists/nationalities"))).ReadAsync<JsonElement>();
        JsonElement first = list.EnumerateArray().First();
        Assert.Equal("SA", first.GetProperty("code").GetString());
        return first.GetProperty("id").GetGuid();
    }

    internal static object Student(Guid nationalityId, string idNumber, string first = "سالم", string gender = "Male") => new
    {
        nameAr = new { first, father = "خالد", grandfather = "محمد", family = "التجريبي" },
        nameEn = new { first = "Salem", father = "Khaled", grandfather = "Mohammed", family = "Test" },
        gender,
        nationalityId,
        idType = "NationalId",
        idNumber,
        dateOfBirth = "2016-03-10",
        primaryLanguage = "Arabic",
        address = new { buildingNumber = "1234", street = "شارع تجريبي", district = "حي تجريبي", city = "الرياض", postalCode = "12345", additionalNumber = "5678" },
        social = new { livesWith = "الوالدين", siblingOrder = 2, hasFriendsOfSameAge = true, leisureActivities = new[] { "حدائق", "زيارات" } },
        noor = new { username = "test.user" },
    };

    internal static async Task<JsonElement> RegisterAsync(HttpClient client, Guid branchId, object student)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(TestApi.Url(Students), new { branchId, student });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<JsonElement>();
    }

    /// <summary>A guardian made from the student's ID number, so every student gets its own father.</summary>
    internal static object GuardianFor(string idNumber) => new
    {
        parent = FamilyTests.Father("2" + idNumber[1..], "058" + idNumber[^7..], $"g{idNumber}@parents.test"),
        link = new { relation = "Father", hasAccess = true, isPrimary = true },
    };

    /// <summary>Registers the student with a primary guardian in the same request (review fix: an active student
    /// needs one).</summary>
    internal static async Task<JsonElement> RegisterWithGuardianAsync(HttpClient client, Guid branchId, Guid nationalityId, string idNumber, string first = "سالم")
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(TestApi.Url(Students), new
        {
            branchId, student = Student(nationalityId, idNumber, first), guardians = new[] { GuardianFor(idNumber) },
        });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<JsonElement>();
    }

    [Fact]
    public async Task RegisterAStudent_TheNumberFollowsTheId_AndTheIdIsUniqueAndNotAudited()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await SaudiAsync(sara);

        JsonElement student = await RegisterAsync(sara, Riyadh, Student(saudi, "1100000001"));
        Assert.Equal("RA1100000001", student.GetProperty("studentNumber").GetString());
        Assert.Equal("سالم خالد محمد التجريبي", student.GetProperty("fullNameAr").GetString());
        Assert.Equal("Applicant", student.GetProperty("status").GetString());
        Assert.Equal("12345", student.GetProperty("address").GetProperty("postalCode").GetString());
        Assert.Equal(2, student.GetProperty("social").GetProperty("siblingOrder").GetInt32());

        HttpResponseMessage again = await sara.PostAsJsonAsync(TestApi.Url(Students), new { branchId = Riyadh, student = Student(saudi, "1100000001", "فهد") });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("students.students.id_number_taken", await again.CodeAsync());

        Guid id = student.GetProperty("id").GetGuid();
        string? audited = await Factory.ScalarAsync<string?>(
            "select new_values::text from shared.audit_logs where entity_name = 'Student' and entity_id = @id limit 1", ("id", id.ToString()));
        Assert.NotNull(audited);
        Assert.DoesNotContain("1100000001", audited);

        // Required fields and formats.
        HttpResponseMessage bad = await sara.PostAsJsonAsync(TestApi.Url(Students), new
        {
            branchId = Riyadh,
            student = new { nameAr = new { first = "سالم" }, gender = "X", nationalityId = saudi, idType = "NationalId", dateOfBirth = "2016-03-10" },
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task UpdateKeepsTheId_UsesTheETag_AndListsSearchByNameAndNumber()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await SaudiAsync(sara);
        JsonElement student = await RegisterAsync(sara, Riyadh, Student(saudi, "1100000002"));
        Guid id = student.GetProperty("id").GetGuid();

        HttpResponseMessage get = await sara.GetAsync(TestApi.Url($"{Students}/{id}"));
        string etag = get.Headers.ETag!.Tag;

        HttpResponseMessage changeId = await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{id}"), Student(saudi, "1100000099"));
        Assert.Equal(HttpStatusCode.Conflict, changeId.StatusCode);
        Assert.Equal("students.students.id_change_needs_code", await changeId.CodeAsync());

        using HttpRequestMessage put = new(HttpMethod.Put, TestApi.Url($"{Students}/{id}")) { Content = JsonContent.Create(Student(saudi, "1100000002", "ماجد")) };
        put.Headers.IfMatch.Add(new EntityTagHeaderValue(etag));
        HttpResponseMessage updated = await sara.SendAsync(put);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.StartsWith("ماجد", (await updated.ReadAsync<JsonElement>()).GetProperty("fullNameAr").GetString());

        using HttpRequestMessage stale = new(HttpMethod.Put, TestApi.Url($"{Students}/{id}")) { Content = JsonContent.Create(Student(saudi, "1100000002")) };
        stale.Headers.IfMatch.Add(new EntityTagHeaderValue(etag));
        Assert.Equal(HttpStatusCode.Conflict, (await sara.SendAsync(stale)).StatusCode);

        JsonElement byName = await (await sara.GetAsync(TestApi.Url($"{Students}?branchId={Riyadh}&search=ماجد"))).ReadAsync<JsonElement>();
        Assert.Equal(id, byName.GetProperty("items").EnumerateArray().Single().GetProperty("id").GetGuid());
        JsonElement byNumber = await (await sara.GetAsync(TestApi.Url($"{Students}?branchId={Riyadh}&search=ra1100000002"))).ReadAsync<JsonElement>();
        Assert.Equal(1, byNumber.GetProperty("totalCount").GetInt32());

        // Review fix (S-AC-17): no guardian yet, so the student cannot be made active.
        HttpResponseMessage refused = await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{id}/status"), new { status = "Active" });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("students.guardians.required", await refused.CodeAsync());
        await FamilyTests.AddGuardianAsync(sara, id, GuardianFor("1100000002"));

        HttpResponseMessage status = await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{id}/status"), new { status = "Active" });
        Assert.Equal("Active", (await status.ReadAsync<JsonElement>()).GetProperty("status").GetString());
    }

    /// <summary>An entry that a list no longer offers stays on the files that have it, and they can be saved. It is not chosen anew.</summary>
    [Theory]
    [InlineData("nationalityId")]
    [InlineData("birthCountryId")]
    public async Task AnInactiveEntryOfTheList_IsSavedOnlyWhenTheStudentHasIt(string field)
    {
        using HttpClient sara = await SaraAsync();
        JsonElement[] list = [.. (await SchoolWorld.SendAsync(sara, HttpMethod.Get, $"{Students}/lists/nationalities", null, HttpStatusCode.OK)).EnumerateArray()];
        (Guid own, Guid other, Guid active) = (Id(list[0]), Id(list[1]), Id(list[2]));
        Guid id = (await RegisterAsync(sara, Riyadh, With(own, "1100000021"))).GetProperty("id").GetGuid();
        await Factory.ExecuteAsync("update students.nationalities set \"IsActive\" = false where \"Id\" = any(@ids)", ("ids", new[] { own, other }));

        JsonElement saved = await SchoolWorld.SendAsync(sara, HttpMethod.Put, $"{Students}/{id}", With(own, "1100000021", "ماجد"), HttpStatusCode.OK);
        Assert.Equal(own, saved.GetProperty(field).GetGuid());
        Assert.StartsWith("ماجد", saved.GetProperty("fullNameAr").GetString());

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "students.students.nationality_invalid",
            sara.PutAsJsonAsync(TestApi.Url($"{Students}/{id}"), With(other, "1100000021")));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "students.students.nationality_invalid",
            sara.PostAsJsonAsync(TestApi.Url(Students), new { branchId = Riyadh, student = With(own, "1100000022") }));

        // What one field has already is no reason to choose it for the other.
        JsonObject both = With(own, "1100000021");
        both["nationalityId"] = own;
        both["birthCountryId"] = own;
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "students.students.nationality_invalid",
            sara.PutAsJsonAsync(TestApi.Url($"{Students}/{id}"), both));

        // Once it was changed, the way back is closed.
        await SchoolWorld.SendAsync(sara, HttpMethod.Put, $"{Students}/{id}", With(active, "1100000021"), HttpStatusCode.OK);
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "students.students.nationality_invalid",
            sara.PutAsJsonAsync(TestApi.Url($"{Students}/{id}"), With(own, "1100000021")));

        static Guid Id(JsonElement entry) => entry.GetProperty("id").GetGuid();

        JsonObject With(Guid entry, string idNumber, string first = "سالم")
        {
            JsonObject student = JsonSerializer.SerializeToNode(Student(Id(list[2]), idNumber, first))!.AsObject();
            student[field] = entry;
            return student;
        }
    }

    [Fact]
    public async Task OtherBranchesAndReadOnlyRolesCannotChangeTheStudent()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid saudi = await SaudiAsync(ahmed);
        JsonElement inJeddah = await RegisterAsync(ahmed, Jeddah, Student(saudi, "1100000003"));
        JsonElement inRiyadh = await RegisterAsync(ahmed, Riyadh, Student(saudi, "1100000004"));

        // Mohamed (specialist in Riyadh and Dammam) reads Riyadh students but changes none and sees no Jeddah student.
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        Assert.Equal(HttpStatusCode.OK, (await mohamed.GetAsync(TestApi.Url($"{Students}/{inRiyadh.GetProperty("id").GetGuid()}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mohamed.GetAsync(TestApi.Url($"{Students}/{inJeddah.GetProperty("id").GetGuid()}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mohamed.GetAsync(TestApi.Url($"{Students}?branchId={Jeddah}"))).StatusCode);
        HttpResponseMessage edit = await mohamed.PutAsJsonAsync(TestApi.Url($"{Students}/{inRiyadh.GetProperty("id").GetGuid()}"), Student(saudi, "1100000004"));
        Assert.Equal(HttpStatusCode.NotFound, edit.StatusCode);
        HttpResponseMessage register = await mohamed.PostAsJsonAsync(TestApi.Url(Students), new { branchId = Riyadh, student = Student(saudi, "1100000005") });
        Assert.Equal(HttpStatusCode.NotFound, register.StatusCode);
    }

    [Fact]
    public async Task PreviousSchoolsAndPhoto()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await SaudiAsync(sara);
        Guid id = (await RegisterAsync(sara, Riyadh, Student(saudi, "1100000006"))).GetProperty("id").GetGuid();

        HttpResponseMessage added = await sara.PostAsJsonAsync(TestApi.Url($"{Students}/{id}/previous-schools"),
            new { schoolName = "مدرسة تجريبية", year = "2024-2025", lastGrade = "الثاني", average = 95.5m });
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        Guid row = (await added.ReadAsync<JsonElement>()).GetProperty("id").GetGuid();
        HttpResponseMessage wrong = await sara.PostAsJsonAsync(TestApi.Url($"{Students}/{id}/previous-schools"), new { schoolName = "", average = 120 });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        HttpResponseMessage changed = await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{id}/previous-schools/{row}"), new { schoolName = "مدرسة أخرى", average = 90 });
        Assert.Equal("مدرسة أخرى", (await changed.ReadAsync<JsonElement>()).GetProperty("schoolName").GetString());
        JsonElement file = await (await sara.GetAsync(TestApi.Url($"{Students}/{id}"))).ReadAsync<JsonElement>();
        Assert.Equal(1, file.GetProperty("previousSchools").GetArrayLength());
        Assert.Equal(HttpStatusCode.NoContent, (await sara.DeleteAsync(TestApi.Url($"{Students}/{id}/previous-schools/{row}"))).StatusCode);

        MultipartFormDataContent form = [];
        ByteArrayContent content = new(Png);
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(content, "file", "photo.png");
        HttpResponseMessage photo = await sara.PutAsync(TestApi.Url($"{Students}/{id}/photo"), form);
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        Assert.True((await photo.ReadAsync<JsonElement>()).GetProperty("hasPhoto").GetBoolean());
        HttpResponseMessage image = await sara.GetAsync(TestApi.Url($"{Students}/{id}/photo"));
        Assert.Equal("image/png", image.Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.OK, (await sara.DeleteAsync(TestApi.Url($"{Students}/{id}/photo"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sara.GetAsync(TestApi.Url($"{Students}/{id}/photo"))).StatusCode);

        JsonElement levels = await (await sara.GetAsync(TestApi.Url($"{Students}/lists/education-levels"))).ReadAsync<JsonElement>();
        Assert.Equal(8, levels.GetArrayLength());
    }
}
