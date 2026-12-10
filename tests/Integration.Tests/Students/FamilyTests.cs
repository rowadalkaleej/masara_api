using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>Students plan ST2: guardians are users (S2), one primary (S6), access rules (F4), families (S3),
/// brothers and sisters (S4) and the relations view (S10). All values are made up.</summary>
public sealed class FamilyTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Students = "/api/v1/students";

    internal static object Father(string nationalId = "1000000001", string phone = "0501111111", string email = "father@parents.test") => new
    {
        email,
        phone,
        gender = "Male",
        nationalId,
        occupation = "مهندس",
        person = new { firstNameAr = "خالد", fatherNameAr = "محمد", grandfatherNameAr = "علي", familyNameAr = "التجريبي", idType = "NationalId" },
    };

    private static object Mother() => new
    {
        email = "mother@parents.test",
        phone = "0502222222",
        gender = "Female",
        nationalId = "1000000002",
        person = new { firstNameAr = "نورة", familyNameAr = "التجريبي" },
    };

    internal static async Task<JsonElement> AddGuardianAsync(HttpClient client, Guid studentId, object body, HttpStatusCode expected = HttpStatusCode.Created)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(TestApi.Url($"{Students}/{studentId}/parents"), body);
        Assert.Equal(expected, response.StatusCode);
        return expected == HttpStatusCode.Created ? await response.ReadAsync<JsonElement>() : default;
    }

    [Fact]
    public async Task GuardiansAreUsers_OnePrimary_AndBrothersJoinTheFamily()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        Guid first = (await StudentFileTests.RegisterAsync(sara, Riyadh, StudentFileTests.Student(saudi, "1200000001"))).GetProperty("id").GetGuid();

        JsonElement father = await AddGuardianAsync(sara, first, new { parent = Father(), link = new { relation = "Father", hasAccess = true } });
        Assert.True(father.GetProperty("isPrimary").GetBoolean());
        Assert.True(father.GetProperty("isLegalGuardian").GetBoolean());
        Assert.Equal(1, father.GetProperty("kinshipDegree").GetInt32());
        Assert.True(father.GetProperty("parent").GetProperty("hasParentRole").GetBoolean());
        Assert.Equal("+966501111111", father.GetProperty("parent").GetProperty("phone").GetString());
        Assert.Equal("خالد محمد علي التجريبي", father.GetProperty("parent").GetProperty("fullName").GetString());
        Guid fatherId = father.GetProperty("userId").GetGuid();
        Assert.Contains(Factory.Emails.Sent, m => m.To == "father@parents.test");

        // The mother without access; the father stays the only one with access, so he cannot be unlinked.
        JsonElement mother = await AddGuardianAsync(sara, first, new { parent = Mother(), link = new { relation = "Mother", hasAccess = false } });
        Assert.False(mother.GetProperty("hasAccess").GetBoolean());
        Assert.False(mother.GetProperty("parent").GetProperty("hasParentRole").GetBoolean());
        Guid motherId = mother.GetProperty("userId").GetGuid();
        HttpResponseMessage unlink = await sara.DeleteAsync(TestApi.Url($"{Students}/{first}/parents/{fatherId}"));
        Assert.Equal(HttpStatusCode.Conflict, unlink.StatusCode);
        Assert.Equal("students.guardians.access_required", await unlink.CodeAsync());

        // Making the mother primary with access moves the flag.
        HttpResponseMessage primary = await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{first}/parents/{motherId}"),
            new { link = new { relation = "Mother", hasAccess = true, isPrimary = true } });
        Assert.Equal(HttpStatusCode.OK, primary.StatusCode);
        JsonElement guardians = await (await sara.GetAsync(TestApi.Url($"{Students}/{first}/parents"))).ReadAsync<JsonElement>();
        Assert.Equal(motherId, guardians.EnumerateArray().Single(g => g.GetProperty("isPrimary").GetBoolean()).GetProperty("userId").GetGuid());
        Assert.True(guardians.EnumerateArray().Single(g => g.GetProperty("userId").GetGuid() == motherId).GetProperty("parent").GetProperty("hasParentRole").GetBoolean());

        // A primary cannot just drop the flag.
        HttpResponseMessage drop = await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{first}/parents/{motherId}"),
            new { link = new { relation = "Mother", hasAccess = true, isPrimary = false } });
        Assert.Equal("students.guardians.primary_required", await drop.CodeAsync());

        // A brother: staff find the father by his ID number and link him; the brother joins the family.
        Guid second = (await StudentFileTests.RegisterAsync(sara, Riyadh, StudentFileTests.Student(saudi, "1200000002", "فهد"))).GetProperty("id").GetGuid();
        JsonElement found = await (await sara.GetAsync(TestApi.Url($"{Students}/branches/{Riyadh}/parents/find?nationalId=1000000001"))).ReadAsync<JsonElement>();
        Assert.Equal(fatherId, found.GetProperty("id").GetGuid());
        await AddGuardianAsync(sara, second, new { userId = fatherId, link = new { relation = "Father", hasAccess = true } });
        await AddGuardianAsync(sara, second, new { userId = fatherId, link = new { relation = "Father" } }, HttpStatusCode.Conflict);

        JsonElement relations = await (await sara.GetAsync(TestApi.Url($"{Students}/{first}/relations"))).ReadAsync<JsonElement>();
        JsonElement brother = relations.GetProperty("siblings").EnumerateArray().Single();
        Assert.Equal(second, brother.GetProperty("studentId").GetGuid());
        Assert.Equal("Brother", brother.GetProperty("relation").GetString());
        Assert.Equal("SameFamily", brother.GetProperty("source").GetString());
        Assert.Equal(2, relations.GetProperty("family").GetProperty("members").GetArrayLength());
        Assert.Equal(fatherId, relations.GetProperty("family").GetProperty("headUserId").GetGuid());

        // The Parents page finds the father by phone, with his two children.
        JsonElement parents = await (await sara.GetAsync(TestApi.Url($"{Students}/branches/{Riyadh}/parents?search=0501111111"))).ReadAsync<JsonElement>();
        Assert.Equal(2, parents.GetProperty("items").EnumerateArray().Single().GetProperty("childrenCount").GetInt32());
        JsonElement details = await (await sara.GetAsync(TestApi.Url($"{Students}/branches/{Riyadh}/parents/{fatherId}"))).ReadAsync<JsonElement>();
        Assert.Equal(2, details.GetProperty("children").GetArrayLength());

        // Another user cannot take the father's phone in any form.
        HttpResponseMessage clash = await sara.PostAsJsonAsync(TestApi.Url($"{Students}/{second}/parents"), new
        {
            parent = new { email = "uncle@parents.test", phone = "+966 50 111 1111", nationalId = "1000000009", person = new { firstNameAr = "سعد", familyNameAr = "التجريبي" } },
            link = new { relation = "Uncle" },
        });
        Assert.Equal(HttpStatusCode.Conflict, clash.StatusCode);
        Assert.Equal("students.parents.contact_mismatch", await clash.CodeAsync());
    }

    [Fact]
    public async Task OthersAlwaysHaveAccess_AndUnlinkingTheLastAccessRemovesTheSignIn()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        Guid student = (await StudentFileTests.RegisterAsync(sara, Riyadh, StudentFileTests.Student(saudi, "1200000003"))).GetProperty("id").GetGuid();

        JsonElement father = await AddGuardianAsync(sara, student, new { parent = Father("1000000003", "0503333333", "f3@parents.test"), link = new { relation = "Father" } });
        JsonElement aunt = await AddGuardianAsync(sara, student, new
        {
            parent = new { email = "aunt@parents.test", phone = "0504444444", nationalId = "1000000004", person = new { firstNameAr = "هند", familyNameAr = "التجريبي" } },
            link = new { relation = "Aunt", hasAccess = false, isEmergencyContact = true },
        });
        Assert.True(aunt.GetProperty("hasAccess").GetBoolean());
        Assert.Equal(3, aunt.GetProperty("kinshipDegree").GetInt32());

        // A deceased father keeps his record with no access; the aunt still has access.
        Guid fatherId = father.GetProperty("userId").GetGuid();
        HttpResponseMessage deceased = await sara.PutAsJsonAsync(TestApi.Url($"{Students}/{student}/parents/{fatherId}"),
            new { link = new { relation = "Father", hasAccess = true, isAlive = false, isPrimary = true } });
        Assert.False((await deceased.ReadAsync<JsonElement>()).GetProperty("hasAccess").GetBoolean());
        Assert.False(await Factory.ScalarAsync<bool>("select \"IsActive\" from identity.users where \"Id\" = @id", ("id", fatherId)));

        // Unlinking the aunt when she is the only one with access is refused.
        HttpResponseMessage unlink = await sara.DeleteAsync(TestApi.Url($"{Students}/{student}/parents/{aunt.GetProperty("userId").GetGuid()}"));
        Assert.Equal("students.guardians.access_required", await unlink.CodeAsync());
    }

    [Fact]
    public async Task AddedBrothers_InOtherBranches_ShowOnlyNameBranchAndGrade()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(ahmed);
        Guid inRiyadh = (await StudentFileTests.RegisterAsync(ahmed, Riyadh, StudentFileTests.Student(saudi, "1200000005"))).GetProperty("id").GetGuid();
        Guid inJeddah = (await StudentFileTests.RegisterAsync(ahmed, Jeddah, StudentFileTests.Student(saudi, "1200000006", "ريم", "Female"))).GetProperty("id").GetGuid();

        using HttpClient sara = await SaraAsync();
        HttpResponseMessage add = await sara.PostAsJsonAsync(TestApi.Url($"{Students}/{inRiyadh}/siblings"), new { studentId = inJeddah });
        Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        JsonElement sister = (await add.ReadAsync<JsonElement>()).EnumerateArray().Single();
        Assert.Equal("Sister", sister.GetProperty("relation").GetString());
        Assert.Equal("Added", sister.GetProperty("source").GetString());
        // Sara teaches in Jeddah but may not view its students: name and branch only.
        Assert.True(sister.GetProperty("isLimited").GetBoolean());
        Assert.Equal(JsonValueKind.Null, sister.GetProperty("studentNumber").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await sara.PostAsJsonAsync(TestApi.Url($"{Students}/{inRiyadh}/siblings"), new { studentId = inJeddah })).StatusCode);

        // The organization administrator sees the full link from the other side.
        JsonElement fromJeddah = await (await ahmed.GetAsync(TestApi.Url($"{Students}/{inJeddah}/relations"))).ReadAsync<JsonElement>();
        JsonElement brother = fromJeddah.GetProperty("siblings").EnumerateArray().Single();
        Assert.Equal("Brother", brother.GetProperty("relation").GetString());
        Assert.False(brother.GetProperty("isLimited").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await sara.DeleteAsync(TestApi.Url($"{Students}/{inRiyadh}/siblings/{inJeddah}"))).StatusCode);
        Assert.Equal(0, (await (await ahmed.GetAsync(TestApi.Url($"{Students}/{inJeddah}/relations"))).ReadAsync<JsonElement>()).GetProperty("siblings").GetArrayLength());
    }

    [Fact]
    public async Task TheFamilyRecordKeepsTheSocialResearchFields()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        Guid student = (await StudentFileTests.RegisterAsync(sara, Riyadh, StudentFileTests.Student(saudi, "1200000007"))).GetProperty("id").GetGuid();
        Guid fatherId = (await AddGuardianAsync(sara, student, new { parent = Father("1000000007", "0507777777", "f7@parents.test"), link = new { relation = "Father" } }))
            .GetProperty("userId").GetGuid();
        Guid familyId = (await (await sara.GetAsync(TestApi.Url($"{Students}/{student}"))).ReadAsync<JsonElement>()).GetProperty("familyId").GetGuid();

        HttpResponseMessage update = await sara.PutAsJsonAsync(TestApi.Url($"{Students}/families/{familyId}"), new
        {
            familyCardNumber = "FC-1", headUserId = fatherId, membersCount = 6, sonsCount = 2, daughtersCount = 2,
            housingType = "فيلا", incomeLevel = "متوسط", parentsRelated = true, parentsRelationText = "أبناء عم",
            address = new { buildingNumber = "1234", postalCode = "12345" },
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        JsonElement family = await update.ReadAsync<JsonElement>();
        Assert.Equal("أبناء عم", family.GetProperty("parentsRelationText").GetString());
        Assert.Equal(6, family.GetProperty("membersCount").GetInt32());

        HttpResponseMessage badHead = await sara.PutAsJsonAsync(TestApi.Url($"{Students}/families/{familyId}"), new { headUserId = Guid.NewGuid() });
        Assert.Equal("students.families.head_invalid", await badHead.CodeAsync());

        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        Assert.Equal(HttpStatusCode.OK, (await mohamed.GetAsync(TestApi.Url($"{Students}/families/{familyId}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mohamed.PutAsJsonAsync(TestApi.Url($"{Students}/families/{familyId}"), new { membersCount = 1 })).StatusCode);
    }
}
