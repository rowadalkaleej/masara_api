using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Integration.Tests.Acceptance;
using Integration.Tests.EducationalFoundation;
using Integration.Tests.Students;

namespace Integration.Tests.SpecialEducation;

/// <summary>
/// masara_docs issue 58: medical categories and diagnoses, and who maintains them (issue 112: only the Head Supervisor). Layla is the Head Supervisor, Huda
/// and Omar are Supervisors in Riyadh and Jeddah, Mohamed is a specialist (a care team member).
/// </summary>
public sealed class MedicalCatalogTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Supervisor = "branch_special_education_supervisor";
    private const string HeadSupervisor = "special_education_supervisor";
    private const string Manage = "catalog.special_education.manage";
    private const string Catalog = "/api/v1/catalog";
    private const string Categories = $"{Catalog}/medical-categories";
    private const string Diagnoses = $"{Catalog}/medical-diagnoses";

    private static readonly string[] ViewOnly = ["catalog.view"];
    private static readonly string[] WithManage = ["catalog.view", Manage];

    [Fact]
    public async Task AHeadSupervisor_CreatesAndEdits()
    {
        using HttpClient layla = await LaylaAsync();
        (Guid category, Guid diagnosis) = await CreatePairAsync(layla);

        JsonElement renamed = await SendAsync(layla, HttpMethod.Put, $"{Categories}/{category}", Named("CAT", "Renamed"), HttpStatusCode.OK);
        Assert.Equal("Renamed CAT", renamed.GetProperty("nameEn").GetString());
        renamed = await SendAsync(layla, HttpMethod.Put, $"{Diagnoses}/{diagnosis}", Diagnosis("DX", category, name: "Renamed"), HttpStatusCode.OK);
        Assert.Equal("Renamed DX", renamed.GetProperty("nameEn").GetString());
    }

    [Fact]
    public async Task AnAdministrator_GivesThePermissionToNoOtherRole_ButMayRestoreItToTheHeadSupervisor()
    {
        using HttpClient ahmed = await AhmedAsync();
        HttpResponseMessage created = await ahmed.PostAsJsonAsync(TestApi.Url("/api/v1/identity/roles"),
            new { nameAr = "محرر الدليل", nameEn = "Catalog maintainer", level = "platform", permissions = WithManage });
        Assert.Equal("identity.delegation.exceeds_scope", await created.CodeAsync());

        string custom = $"/api/v1/identity/roles/{Id(await SendAsync(ahmed, HttpMethod.Post, "/api/v1/identity/roles",
            new { nameAr = "قارئ الدليل", nameEn = "Catalog reader", level = "platform", permissions = ViewOnly }, HttpStatusCode.Created))}/permissions";
        HttpResponseMessage extended = await ahmed.PutAsJsonAsync(TestApi.Url(custom), new { permissions = WithManage });
        Assert.Equal("identity.delegation.exceeds_scope", await extended.CodeAsync());

        // The Supervisor role belongs to one branch, and the catalog to the whole organization.
        string supervisor = $"/api/v1/identity/roles/{await Factory.RoleIdAsync(Supervisor)}/permissions";
        HttpResponseMessage branch = await ahmed.PutAsJsonAsync(TestApi.Url(supervisor), new { permissions = WithManage });
        Assert.False(branch.IsSuccessStatusCode);

        string head = $"/api/v1/identity/roles/{await Factory.RoleIdAsync(HeadSupervisor)}/permissions";
        await SendAsync(ahmed, HttpMethod.Put, head, new { permissions = ViewOnly }, HttpStatusCode.OK);
        await SendAsync(ahmed, HttpMethod.Put, head, new { permissions = WithManage }, HttpStatusCode.OK);
    }

    [Fact]
    public async Task SupervisorsOfEveryBranch_ReadWhatTheHeadSupervisorMade_AndChangeNothing()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        await CreateUserAsync(ahmed, "huda", Supervisor, Riyadh);
        await CreateUserAsync(ahmed, "omar", Supervisor, Jeddah);
        using HttpClient layla = await SignInNewUserAsync("layla");
        using HttpClient huda = await SignInNewUserAsync("huda", Riyadh);
        using HttpClient omar = await SignInNewUserAsync("omar", Jeddah);
        (Guid category, Guid diagnosis) = await CreatePairAsync(layla);

        foreach (HttpClient supervisor in new[] { huda, omar })
        {
            Assert.Equal([category], await IdsAsync(supervisor, Categories));
            Assert.Equal([diagnosis], await IdsAsync(supervisor, Diagnoses));
            await SendAsync(supervisor, HttpMethod.Get, $"{Categories}/{category}", null, HttpStatusCode.OK);
            JsonElement read = await SendAsync(supervisor, HttpMethod.Get, $"{Diagnoses}/{diagnosis}", null, HttpStatusCode.OK);
            Assert.Equal(category, read.GetProperty("ancestors")[0].GetProperty("id").GetGuid());
            await AssertCannotChangeAsync(supervisor, category, diagnosis);
        }
    }

    [Fact]
    public async Task TheHigherRoles_AndTheCareTeam_ReadAsToday_AndChangeNothing()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        await CreateUserAsync(ahmed, "coordinator", "academic_coordinator", Riyadh);
        using HttpClient layla = await SignInNewUserAsync("layla");
        (Guid category, Guid diagnosis) = await CreatePairAsync(layla);
        using HttpClient admin = await AdminAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await SignInNewUserAsync("coordinator", Riyadh);
        using HttpClient mohamed = await MohamedAsync();

        foreach (HttpClient client in new[] { admin, ahmed, sara, coordinator, mohamed })
        {
            await SendAsync(client, HttpMethod.Get, $"{Categories}/{category}", null, HttpStatusCode.OK);
            await SendAsync(client, HttpMethod.Get, $"{Diagnoses}/{diagnosis}", null, HttpStatusCode.OK);
            await AssertCannotChangeAsync(client, category, diagnosis);
        }
    }

    [Fact]
    public async Task AUserWhoStopsBeingHeadSupervisor_IsRefusedOnTheNextChange()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        using HttpClient layla = await SignInNewUserAsync("layla");
        (Guid category, Guid diagnosis) = await CreatePairAsync(layla);
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        using HttpClient mohamed = await MohamedAsync();
        await AssertCannotChangeAsync(mohamed, category, diagnosis);

        HttpResponseMessage given = await AssignAsync(ahmed, mohamedId, await Factory.RoleIdAsync(HeadSupervisor), null);
        Assert.Equal(HttpStatusCode.Created, given.StatusCode);
        Guid assignment = Id(await given.ReadAsync<JsonElement>());
        await SendAsync(mohamed, HttpMethod.Put, $"{Diagnoses}/{diagnosis}", Diagnosis("DX", category, name: "By Mohamed"), HttpStatusCode.OK);

        await SendAsync(ahmed, HttpMethod.Delete, $"/api/v1/identity/users/{mohamedId}/access/{assignment}", null, HttpStatusCode.NoContent);
        await AssertCannotChangeAsync(mohamed, category, diagnosis);
    }

    [Fact]
    public async Task AGuardian_IsRefusedOnEveryCatalogRequest()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        using HttpClient layla = await SignInNewUserAsync("layla");
        (Guid category, Guid diagnosis) = await CreatePairAsync(layla);
        await StudentFileTests.RegisterWithGuardianAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), "1700000081");
        using HttpClient guardian = await GuardianAsync("g1700000081@parents.test", "0580000081");

        string[] segments =
        [
            "medical-categories", "medical-diagnoses", "support-levels", "specializations", "domains", "skill-categories", "developmental-levels",
            "evaluation-scales", "measurement-methods", "skills", "assessment-types", "plan-types", "services", "teaching-strategies",
            "assistive-tool-categories", "assistive-tools",
            "disciplines", "skill-areas", "skill-items", "rating-meanings", "accommodations", "tools",
        ];
        string[] reads =
        [
            .. segments.SelectMany(s => new[] { $"{Catalog}/{s}", $"{Catalog}/{s}/lookup" }),
            $"{Categories}/{category}", $"{Categories}/{category}/usage", $"{Diagnoses}/{diagnosis}", $"{Diagnoses}/{diagnosis}/usage",
        ];
        foreach (string url in reads)
        {
            HttpResponseMessage response = await guardian.GetAsync(TestApi.Url(url));
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{url}: {(int)response.StatusCode}");
        }

        await AssertCannotChangeAsync(guardian, category, diagnosis);
    }

    [Fact]
    public async Task AnExistingHeadSupervisorRole_GainsThePermissionOnce_AndAnAdministratorMayTakeItAway()
    {
        Guid head = await Factory.RoleIdAsync(HeadSupervisor);
        const string drop = "delete from identity.role_permissions where \"RoleId\" = @r and \"PermissionCode\" = @p";
        const string held = "select count(*) from identity.role_permissions where \"RoleId\" = @r and \"PermissionCode\" = @p";

        // A database from the release before: never granted.
        await Factory.ExecuteAsync(drop, ("r", head), ("p", Manage));
        await Factory.ExecuteAsync(
            "delete from identity.system_role_default_grants where \"RoleId\" = @r and \"PermissionCode\" = @p", ("r", head), ("p", Manage));
        await Factory.SeedAsync();
        Assert.Equal(1L, await Factory.ScalarAsync<long>(held, ("r", head), ("p", Manage)));

        await Factory.ExecuteAsync(drop, ("r", head), ("p", Manage));
        await Factory.SeedAsync();
        Assert.Equal(0L, await Factory.ScalarAsync<long>(held, ("r", head), ("p", Manage)));
    }

    [Fact]
    public async Task ADiagnosis_NeedsOneCategory_AndBothNames()
    {
        using HttpClient layla = await LaylaAsync();
        (Guid category, Guid diagnosis) = await CreatePairAsync(layla);

        await AssertInvalidAsync(layla, new { code = "D2", nameAr = "تشخيص", nameEn = "Diagnosis" }, "parentId");
        await AssertInvalidAsync(layla, new { code = "D2", nameAr = "تشخيص", nameEn = "Diagnosis", parentId = diagnosis }, "parentId");
        await AssertInvalidAsync(layla, new { code = "D2", nameEn = "Diagnosis", parentId = category }, "nameAr");
        await AssertInvalidAsync(layla, new { code = "D2", nameAr = "تشخيص", parentId = category }, "nameEn");
        Assert.Equal([diagnosis], await IdsAsync(layla, Diagnoses));
    }

    [Fact]
    public async Task ReferenceCodesSubtypesAndTheSeverityFlag_AreOptional_Returned_AndCanBeCleared()
    {
        using HttpClient layla = await LaylaAsync();
        Guid category = Id(await SendAsync(layla, HttpMethod.Post, Categories, Named("CAT"), HttpStatusCode.Created));

        // No reference code, sub-type or specialization at all: saved, active and offered at once.
        JsonElement bare = await SendAsync(layla, HttpMethod.Post, Diagnoses, Diagnosis("BARE", category), HttpStatusCode.Created);
        Assert.True(bare.GetProperty("isActive").GetBoolean());
        Assert.True(bare.GetProperty("isEffectivelyActive").GetBoolean());
        Assert.False(bare.GetProperty("attributes").GetProperty("usesSeverity").GetBoolean());
        Assert.False(bare.GetProperty("attributes").TryGetProperty("icd10", out _));
        Assert.Equal([Id(bare)], await IdsAsync(layla, $"{Diagnoses}?status=active"));
        JsonElement offered = await SendAsync(layla, HttpMethod.Get, $"{Diagnoses}/lookup", null, HttpStatusCode.OK);
        Assert.Equal(Id(bare), Id(offered.EnumerateArray().Single()));

        // One code without the others, then all three.
        object[] subtypes = [new { code = "one", nameAr = "أول", nameEn = "First" }, new { code = "TWO", nameAr = "ثان", nameEn = "Second" }];
        await SendAsync(layla, HttpMethod.Put, $"{Diagnoses}/{Id(bare)}", Diagnosis("BARE", category, new { icd11 = "6A02.0" }), HttpStatusCode.OK);
        await SendAsync(layla, HttpMethod.Put, $"{Diagnoses}/{Id(bare)}",
            Diagnosis("BARE", category, new { icd10 = "F84.0, F84.1", icd11 = "6A02.0", dsm5Tr = "F84.0", usesSeverity = true, subtypes }), HttpStatusCode.OK);
        JsonElement full = (await SendAsync(layla, HttpMethod.Get, $"{Diagnoses}/{Id(bare)}", null, HttpStatusCode.OK)).GetProperty("attributes");
        Assert.Equal("F84.0, F84.1", full.GetProperty("icd10").GetString());
        Assert.Equal("6A02.0", full.GetProperty("icd11").GetString());
        Assert.Equal("F84.0", full.GetProperty("dsm5Tr").GetString());
        Assert.True(full.GetProperty("usesSeverity").GetBoolean());
        Assert.Equal(["ONE", "TWO"], full.GetProperty("subtypes").EnumerateArray().Select(s => s.GetProperty("code").GetString()));
        Assert.Equal("أول", full.GetProperty("subtypes")[0].GetProperty("nameAr").GetString());

        // Edited away again.
        JsonElement cleared = await SendAsync(layla, HttpMethod.Put, $"{Diagnoses}/{Id(bare)}", Diagnosis("BARE", category), HttpStatusCode.OK);
        Assert.Equal(["usesSeverity"], cleared.GetProperty("attributes").EnumerateObject().Select(p => p.Name));
        Assert.False(cleared.GetProperty("attributes").GetProperty("usesSeverity").GetBoolean());

        // A sub-type is a label with a code of its own.
        object[] twice = [new { code = "A", nameAr = "أ", nameEn = "A" }, new { code = "a", nameAr = "ب", nameEn = "B" }];
        await AssertInvalidAsync(layla, Diagnosis("D2", category, new { subtypes = twice }), "attributes.subtypes[1]");
        object[] unnamed = [new { code = "A", nameAr = "أ" }];
        await AssertInvalidAsync(layla, Diagnosis("D2", category, new { subtypes = unnamed }), "attributes.subtypes[0]");
    }

    [Fact]
    public async Task SeverityScales_NumericSeverity_ReportFields_AndCutOffs_AreNotStored()
    {
        using HttpClient layla = await LaylaAsync();
        Guid category = Id(await SendAsync(layla, HttpMethod.Post, Categories, Named("CAT"), HttpStatusCode.Created));

        // As attributes they are refused, and nothing is saved.
        foreach (string name in new[] { "severityScales", "severity", "reportFields" })
        {
            JsonObject attributes = new() { [name] = 3 };
            await AssertInvalidAsync(layla, Diagnosis("DX", category, attributes), $"attributes.{name}");
        }

        Assert.Empty(await IdsAsync(layla, Diagnoses));

        // Beside the known fields, or inside a sub-type, they are left out of what is saved.
        object[] subtypes = [new { code = "MILD", nameAr = "بسيط", nameEn = "Mild", cutOff = 70, from = 55 }];
        Guid id = Id(await SendAsync(layla, HttpMethod.Post, Diagnoses, new
        {
            code = "DX", nameAr = "تشخيص", nameEn = "Diagnosis", parentId = category, severity = 3, severityScales = subtypes, reportFields = subtypes,
            attributes = new { subtypes },
        }, HttpStatusCode.Created));
        JsonElement saved = await SendAsync(layla, HttpMethod.Get, $"{Diagnoses}/{id}", null, HttpStatusCode.OK);
        Assert.Equal(["subtypes", "usesSeverity"], saved.GetProperty("attributes").EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(["code", "nameAr", "nameEn"],
            saved.GetProperty("attributes").GetProperty("subtypes")[0].EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(saved.EnumerateObject(), p => p.Name is "severity" or "severityScales" or "reportFields");
    }

    [Fact]
    public async Task RequiredSpecializations_AreAddedAndRemoved_OnACategoryAndADiagnosis()
    {
        using HttpClient layla = await LaylaAsync();
        Guid speech = Id(await SendAsync(layla, HttpMethod.Post, $"{Catalog}/specializations", Named("SPEECH"), HttpStatusCode.Created));
        Guid motor = Id(await SendAsync(layla, HttpMethod.Post, $"{Catalog}/specializations", Named("MOTOR"), HttpStatusCode.Created));
        (Guid category, Guid diagnosis) = await CreatePairAsync(layla);

        foreach ((string url, Guid? parentId) in new[] { ($"{Categories}/{category}", (Guid?)null), ($"{Diagnoses}/{diagnosis}", category) })
        {
            Assert.Empty(Specializations(await SendAsync(layla, HttpMethod.Get, url, null, HttpStatusCode.OK)));
            foreach (Guid[] wanted in new Guid[][] { [speech], [speech, motor], [motor], [] })
            {
                await SendAsync(layla, HttpMethod.Put, url, Requiring(parentId, wanted), HttpStatusCode.OK);
                JsonElement read = await SendAsync(layla, HttpMethod.Get, url, null, HttpStatusCode.OK);
                Assert.Equal(wanted.Order(), read.GetProperty("links").GetProperty("requiredSpecializations").EnumerateArray().Select(Id).Order());
            }

            // Only the platform's specializations can be picked.
            HttpResponseMessage wrong = await layla.PutAsJsonAsync(TestApi.Url(url), Requiring(parentId, [diagnosis]));
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        }
    }

    [Fact]
    public async Task TheSeed_HasTheMinistrysCategories_AndThePlannedDiagnoses_UnreviewedAndFullyLinked()
    {
        await StarterSeedTests.SeedStarterAsync(Factory);
        using HttpClient layla = await LaylaAsync();

        JsonElement[] categories = await ItemsAsync(layla, Categories);
        Assert.Equal(["ADHD", "ASD", "COMM", "DB", "EBD", "GEN", "HI", "HLTH", "ID", "LD", "MD", "NDD", "PD", "VI"], Codes(categories));
        Assert.DoesNotContain(categories, c => c.GetProperty("nameEn").GetString()!.Contains("gift", StringComparison.OrdinalIgnoreCase)
            || c.GetProperty("nameAr").GetString()!.Contains("موهب", StringComparison.Ordinal));
        Assert.All(categories, c => Assert.True(c.GetProperty("isActive").GetBoolean()));

        JsonElement[] diagnoses = await ItemsAsync(layla, Diagnoses);
        Assert.Equal(34, diagnoses.Length);
        Assert.Equal(["ADHD", "ASD", "ID", "SLD"], Codes(await ItemsAsync(layla, $"{Diagnoses}?status=active")));
        Assert.Equal(30, (await ItemsAsync(layla, $"{Diagnoses}?status=inactive")).Length);
        JsonElement offered = await SendAsync(layla, HttpMethod.Get, $"{Diagnoses}/lookup", null, HttpStatusCode.OK);
        Assert.Equal(["ADHD", "ASD", "ID", "SLD"], Codes([.. offered.EnumerateArray()]));
        Assert.All(categories.Concat(diagnoses), d => Assert.False(d.GetProperty("isReviewed").GetBoolean()));

        Dictionary<Guid, string[]> ofCategory = [];
        foreach (JsonElement c in categories)
        {
            ofCategory[Id(c)] = Specializations(await SendAsync(layla, HttpMethod.Get, $"{Categories}/{Id(c)}", null, HttpStatusCode.OK));
            Assert.NotEmpty(ofCategory[Id(c)]);
        }

        // A diagnosis has its category's specializations by inheritance, and holds only what it adds: taken from the
        // category, one is gone from the diagnosis too.
        foreach (JsonElement d in diagnoses)
        {
            JsonElement details = await SendAsync(layla, HttpMethod.Get, $"{Diagnoses}/{Id(d)}", null, HttpStatusCode.OK);
            string[] inherited = ofCategory[d.GetProperty("parentId").GetGuid()];
            Assert.Empty(inherited.Intersect(Specializations(details)));
            JsonElement page = await SendAsync(layla, HttpMethod.Get, $"{Diagnoses}/{Id(d)}/links", null, HttpStatusCode.OK);
            JsonElement[] required = [.. page.GetProperty("kinds").EnumerateArray()
                .Single(k => k.GetProperty("segment").GetString() == "specializations").GetProperty("entries").EnumerateArray()];
            Assert.Equal(inherited, Codes(required.Where(r => r.GetProperty("isInherited").GetBoolean())));
            if (d.GetProperty("code").GetString() == "CP")
            {
                Assert.Equal(["OT", "PT"], inherited);
                Assert.Equal(["SET", "SLP"], Specializations(details));
            }

            if (d.GetProperty("code").GetString() == "ASD")
            {
                Assert.Equal(["AUT", "BEH", "OT", "PSY", "SET", "SLP"], Codes(required));
                Assert.Equal("اضطراب طيف التوحد", details.GetProperty("nameAr").GetString());
                JsonElement attributes = details.GetProperty("attributes");
                Assert.Equal("F84.0, F84.1, F84.5, F84.9", attributes.GetProperty("icd10").GetString());
                Assert.Equal("F84.0", attributes.GetProperty("dsm5Tr").GetString());
                Assert.True(attributes.GetProperty("usesSeverity").GetBoolean());
                Assert.Equal(5, attributes.GetProperty("subtypes").GetArrayLength());
            }
        }

        // Search, by code and by either name.
        Assert.Equal(["CP"], Codes(await ItemsAsync(layla, $"{Diagnoses}?search=cerebral")));
        Assert.Equal(["ASD"], Codes(await ItemsAsync(layla, $"{Categories}?search={Uri.EscapeDataString("التوحد")}")));

        // A seeded entry is edited like any other, and seeding again brings nothing back or twice.
        JsonElement autism = diagnoses.Single(d => d.GetProperty("code").GetString() == "ASD");
        await SendAsync(layla, HttpMethod.Put, $"{Diagnoses}/{Id(autism)}", Diagnosis("ASD", autism.GetProperty("parentId").GetGuid(), name: "Edited"), HttpStatusCode.OK);
        await StarterSeedTests.SeedStarterAsync(Factory);
        Assert.Equal(34, (await ItemsAsync(layla, Diagnoses)).Length);
        Assert.Equal("Edited ASD", (await SendAsync(layla, HttpMethod.Get, $"{Diagnoses}/{Id(autism)}", null, HttpStatusCode.OK)).GetProperty("nameEn").GetString());
    }

    private static object Named(string code, string name = "Entry") => new { code, nameAr = $"مدخل {code}", nameEn = $"{name} {code}" };

    private static object Diagnosis(string code, Guid category, object? attributes = null, string name = "Diagnosis") =>
        new { code, nameAr = $"تشخيص {code}", nameEn = $"{name} {code}", parentId = category, attributes };

    private static object Requiring(Guid? parentId, Guid[] requiredSpecializations) =>
        new { nameAr = "مدخل", nameEn = "Entry", parentId, links = new { requiredSpecializations } };

    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    private static string[] Codes(IEnumerable<JsonElement> items) =>
        [.. items.Select(i => i.GetProperty("code").GetString()!).Order(StringComparer.Ordinal)];

    private static string[] Specializations(JsonElement details) =>
        Codes(details.GetProperty("links").GetProperty("requiredSpecializations").EnumerateArray());

    private static Task<JsonElement> SendAsync(HttpClient client, HttpMethod method, string url, object? body, HttpStatusCode expected) =>
        SchoolWorld.SendAsync(client, method, url, body, expected);

    private static async Task<JsonElement[]> ItemsAsync(HttpClient client, string url)
    {
        string paged = $"{url}{(url.Contains('?', StringComparison.Ordinal) ? '&' : '?')}pageSize=100";
        return [.. (await SendAsync(client, HttpMethod.Get, paged, null, HttpStatusCode.OK)).GetProperty("items").EnumerateArray()];
    }

    private static async Task<Guid[]> IdsAsync(HttpClient client, string url) => [.. (await ItemsAsync(client, url)).Select(Id)];

    private static async Task<(Guid Category, Guid Diagnosis)> CreatePairAsync(HttpClient client)
    {
        Guid category = Id(await SendAsync(client, HttpMethod.Post, Categories, Named("CAT"), HttpStatusCode.Created));
        return (category, Id(await SendAsync(client, HttpMethod.Post, Diagnoses, Diagnosis("DX", category), HttpStatusCode.Created)));
    }

    private static async Task AssertCannotChangeAsync(HttpClient client, Guid category, Guid diagnosis)
    {
        await SendAsync(client, HttpMethod.Post, Categories, Named("NEW"), HttpStatusCode.Forbidden);
        await SendAsync(client, HttpMethod.Put, $"{Categories}/{category}", Named("CAT", "Changed"), HttpStatusCode.Forbidden);
        await SendAsync(client, HttpMethod.Post, Diagnoses, Diagnosis("NEW", category), HttpStatusCode.Forbidden);
        await SendAsync(client, HttpMethod.Put, $"{Diagnoses}/{diagnosis}", Diagnosis("DX", category, name: "Changed"), HttpStatusCode.Forbidden);
    }

    private static async Task AssertInvalidAsync(HttpClient client, object body, string field)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(TestApi.Url(Diagnoses), body);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, text);
        Assert.Contains($"\"{field}\"", text, StringComparison.Ordinal);
    }

    private async Task<HttpClient> LaylaAsync()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        return await SignInNewUserAsync("layla");
    }

    private Task<HttpClient> MohamedAsync() => Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);

    private async Task<HttpClient> GuardianAsync(string email, string phone)
    {
        string token = await Factory.Emails.WaitForTokenAsync(email);
        HttpClient client = Factory.CreateClient();
        await client.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/reset-password"), new { token, newPassword = NewPassword });
        JsonElement login = await SendAsync(client, HttpMethod.Post, "/api/v1/identity/auth/login/phone", new { phone, password = NewPassword }, HttpStatusCode.OK);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        return client;
    }
}
