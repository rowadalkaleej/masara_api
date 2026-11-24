using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.EducationalFoundation;

/// <summary>The definition engine through the Catalog's routes: v2:AC-011…019, 022, 026, 028, 030 and FR-DEF-01…08.</summary>
public sealed class CatalogDefinitionTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Api = "/api/v1/catalog";
    private static readonly string[] SignAndVerbal = ["sign", "Verbal"];

    internal static async Task<JsonElement> CreateAsync(HttpClient client, string segment, object body)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(TestApi.Url($"{Api}/{segment}"), body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{segment}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return await response.ReadAsync<JsonElement>();
    }

    internal static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    [Fact]
    public async Task DomainsCategoriesAndSkills_FormATree_WithRevisionsReviewAndUsage()
    {
        using HttpClient ahmed = await AhmedAsync();
        JsonElement domain = await CreateAsync(ahmed, "domains", new { code = "comm", nameAr = "التواصل", nameEn = "Communication" });
        Assert.Equal("COMM", domain.GetProperty("code").GetString());
        JsonElement category = await CreateAsync(ahmed, "skill-categories", new { code = "EXP", nameAr = "اللغة التعبيرية", nameEn = "Expressive language", parentId = Id(domain) });
        JsonElement sub = await CreateAsync(ahmed, "skill-categories", new { code = "EXP-REQ", nameAr = "الطلب", nameEn = "Requesting", parentId = Id(category) });
        JsonElement level = await CreateAsync(ahmed, "developmental-levels", new { code = "L1", nameAr = "المستوى الأول", nameEn = "Level 1", parentId = Id(domain) });

        JsonElement skill = await CreateAsync(ahmed, "skills", new
        {
            code = "REQ-01", nameAr = "يطلب شيئاً مرغوباً", nameEn = "Requests a preferred item", parentId = Id(sub),
            attributes = new
            {
                observableBehavior = new { ar = "يطلب بالكلمة أو بالإشارة", en = "Asks with a word or a sign" },
                developmentalLevel = Id(level).ToString(),
                responseModes = SignAndVerbal,
                mastery = new { text = new { en = "4 of 5 opportunities" }, target = new { successes = 4, opportunities = 5 } },
            },
        });
        Assert.Equal(1, skill.GetProperty("revision").GetInt32());
        Assert.Equal(["Verbal", "Sign"], skill.GetProperty("attributes").GetProperty("responseModes").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(Id(domain), skill.GetProperty("ancestors")[0].GetProperty("id").GetGuid());

        // Review, then a content change clears it and makes revision 2 (D3, D8).
        HttpResponseMessage reviewed = await ahmed.PostAsync(TestApi.Url($"{Api}/skills/{Id(skill)}/review"), null);
        Assert.Equal(HttpStatusCode.OK, reviewed.StatusCode);
        Assert.NotNull((await reviewed.ReadAsync<JsonElement>()).GetProperty("reviewedAt").GetString());
        HttpResponseMessage updated = await ahmed.PutAsJsonAsync(TestApi.Url($"{Api}/skills/{Id(skill)}"), new
        {
            nameAr = "يطلب شيئاً مرغوباً", nameEn = "Requests a preferred item", parentId = Id(sub), changeNote = "9 of 10",
            attributes = new { observableBehavior = new { en = "Asks with a word or a sign" }, developmentalLevel = Id(level).ToString(), mastery = new { text = new { en = "9 of 10" } } },
        });
        JsonElement revised = await updated.ReadAsync<JsonElement>();
        Assert.Equal(2, revised.GetProperty("revision").GetInt32());
        Assert.Equal(JsonValueKind.Null, revised.GetProperty("reviewedAt").ValueKind);
        JsonElement revisions = await (await ahmed.GetAsync(TestApi.Url($"{Api}/skills/{Id(skill)}/revisions"))).ReadAsync<JsonElement>();
        Assert.Equal(2, revisions.GetArrayLength());
        Assert.Equal("4 of 5 opportunities", (await (await ahmed.GetAsync(TestApi.Url($"{Api}/skills/{Id(skill)}/revisions/1"))).ReadAsync<JsonElement>())
            .GetProperty("content").GetProperty("attributes").GetProperty("mastery").GetProperty("text").GetProperty("en").GetString());

        // The code is immutable (D2).
        HttpResponseMessage recode = await ahmed.PutAsJsonAsync(TestApi.Url($"{Api}/domains/{Id(domain)}"), new { code = "OTHER", nameAr = "التواصل", nameEn = "Communication" });
        Assert.Equal(HttpStatusCode.BadRequest, recode.StatusCode);

        // Used definitions cannot be deleted (D7); usage says why.
        HttpResponseMessage delete = await ahmed.DeleteAsync(TestApi.Url($"{Api}/developmental-levels/{Id(level)}"));
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
        Assert.Equal("catalog.developmental_levels.in_use", await delete.CodeAsync());
        JsonElement usage = await (await ahmed.GetAsync(TestApi.Url($"{Api}/domains/{Id(domain)}/usage"))).ReadAsync<JsonElement>();
        Assert.Contains(usage.EnumerateArray(), u => u.GetProperty("kind").GetString() == "catalog.skill_category");

        // Deactivating the domain makes the skill effectively inactive (FR-DEF-03): pickers stop offering it.
        Assert.Equal(HttpStatusCode.OK, (await ahmed.PostAsync(TestApi.Url($"{Api}/domains/{Id(domain)}/deactivate"), null)).StatusCode);
        JsonElement picker = await (await ahmed.GetAsync(TestApi.Url($"{Api}/skills/lookup"))).ReadAsync<JsonElement>();
        Assert.Equal(0, picker.GetArrayLength());
        JsonElement still = await (await ahmed.GetAsync(TestApi.Url($"{Api}/skills/{Id(skill)}"))).ReadAsync<JsonElement>();
        Assert.True(still.GetProperty("isActive").GetBoolean());
        Assert.False(still.GetProperty("isEffectivelyActive").GetBoolean());

        // A new category under an inactive domain is refused.
        HttpResponseMessage underInactive = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/skill-categories"), new { code = "X1", nameAr = "س", nameEn = "X", parentId = Id(domain) });
        Assert.Equal(HttpStatusCode.BadRequest, underInactive.StatusCode);
    }

    [Fact]
    public async Task Prerequisites_NeverFormACycle()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid domain = Id(await CreateAsync(ahmed, "domains", new { code = "MOT", nameAr = "الحركة", nameEn = "Motor" }));
        Guid category = Id(await CreateAsync(ahmed, "skill-categories", new { code = "FINE", nameAr = "الدقيقة", nameEn = "Fine motor", parentId = domain }));
        object Skill(string code, params Guid[] prerequisites) => new
        {
            code, nameAr = $"مهارة {code}", nameEn = $"Skill {code}", parentId = category,
            attributes = new { observableBehavior = new { en = "Does it" } },
            links = new { prerequisites },
        };
        Guid a = Id(await CreateAsync(ahmed, "skills", Skill("A1")));
        Guid b = Id(await CreateAsync(ahmed, "skills", Skill("B1", a)));
        HttpResponseMessage cycle = await ahmed.PutAsJsonAsync(TestApi.Url($"{Api}/skills/{a}"), Skill("A1", b));
        Assert.Equal(HttpStatusCode.BadRequest, cycle.StatusCode);
        Assert.Contains("catalog.skills.prerequisite_cycle", await cycle.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Scales_RefuseNotAssessedAsALevel_AndMethodsNeedAScale()
    {
        using HttpClient ahmed = await AhmedAsync();
        static object Levels(params (int Value, string Code, bool Mastery)[] levels) =>
            levels.Select(l => new { value = l.Value, code = l.Code, nameAr = l.Code, nameEn = l.Code, meetsMastery = l.Mastery }).ToArray();

        HttpResponseMessage reserved = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/evaluation-scales"), new
        {
            code = "BAD", nameAr = "سلم", nameEn = "Scale",
            attributes = new { dimension = "Achievement", levels = Levels((0, "NOT_ASSESSED", false), (1, "DONE", true)) },
        });
        Assert.Equal(HttpStatusCode.BadRequest, reserved.StatusCode);
        Assert.Contains("catalog.evaluation_scales.reserved_level", await reserved.Content.ReadAsStringAsync());

        JsonElement scale = await CreateAsync(ahmed, "evaluation-scales", new
        {
            code = "ACH-04", nameAr = "سلم الإنجاز", nameEn = "Achievement 0-4",
            attributes = new { dimension = "Achievement", levels = Levels((0, "NA0", false), (1, "EMERGING", false), (2, "MASTERED", true)) },
        });
        Assert.Equal(3, scale.GetProperty("attributes").GetProperty("levels").GetArrayLength());

        HttpResponseMessage noScale = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/measurement-methods"),
            new { code = "LVL", nameAr = "مستوى", nameEn = "Level", attributes = new { kind = "AchievementLevel" } });
        Assert.Equal(HttpStatusCode.BadRequest, noScale.StatusCode);

        JsonElement method = await CreateAsync(ahmed, "measurement-methods",
            new { code = "LVL", nameAr = "مستوى", nameEn = "Level", attributes = new { kind = "AchievementLevel", scale = Id(scale).ToString() } });
        Assert.Equal("Achievement", method.GetProperty("attributes").GetProperty("dimension").GetString());
        JsonElement percent = await CreateAsync(ahmed, "measurement-methods",
            new { code = "PCT", nameAr = "نسبة", nameEn = "Percentage", attributes = new { kind = "Percentage" } });
        Assert.Equal("Percent", percent.GetProperty("attributes").GetProperty("unit").GetString());
    }

    [Fact]
    public async Task PlanTypeInterventionLinks_AreOneRelation_EditableFromBothSides()
    {
        using HttpClient ahmed = await AhmedAsync();
        JsonElement intervention = await CreateAsync(ahmed, "intervention-types",
            new { code = "SPEECH", nameAr = "علاج النطق", nameEn = "Speech therapy", attributes = new { deliveryMethod = "Both" } });
        JsonElement plan = await CreateAsync(ahmed, "plan-types", new
        {
            code = "IEP", nameAr = "الخطة الفردية", nameEn = "IEP", attributes = new { role = "Overarching" },
            links = new { interventions = new[] { Id(intervention) } },
        });

        JsonElement seen = await (await ahmed.GetAsync(TestApi.Url($"{Api}/intervention-types/{Id(intervention)}"))).ReadAsync<JsonElement>();
        Assert.Equal(Id(plan), seen.GetProperty("links").GetProperty("planTypes")[0].GetProperty("id").GetGuid());

        // Removing it from the intervention's side removes it from the plan type.
        await ahmed.PutAsJsonAsync(TestApi.Url($"{Api}/intervention-types/{Id(intervention)}"), new
        {
            nameAr = "علاج النطق", nameEn = "Speech therapy", attributes = new { deliveryMethod = "Both" }, links = new { planTypes = Array.Empty<Guid>() },
        });
        JsonElement after = await (await ahmed.GetAsync(TestApi.Url($"{Api}/plan-types/{Id(plan)}"))).ReadAsync<JsonElement>();
        Assert.Equal(0, after.GetProperty("links").GetProperty("interventions").GetArrayLength());
    }

    [Fact]
    public async Task BranchUsers_ReadButNeverWriteCompanyDefinitions()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid domain = Id(await CreateAsync(ahmed, "domains", new { code = "SOC", nameAr = "الاجتماعي", nameEn = "Social" }));
        using HttpClient sara = await SaraAsync();
        Assert.Equal(HttpStatusCode.OK, (await sara.GetAsync(TestApi.Url($"{Api}/domains"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sara.PostAsJsonAsync(TestApi.Url($"{Api}/domains"), new { code = "X2", nameAr = "س", nameEn = "X" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sara.PostAsync(TestApi.Url($"{Api}/domains/{domain}/deactivate"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sara.PostAsync(TestApi.Url($"{Api}/domains/{domain}/review"), null)).StatusCode);
    }

    [Fact]
    public async Task Diagnoses_NeedACodeUnlessUnclassified_AndCategoriesRefuseCycles()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid root = Id(await CreateAsync(ahmed, "diagnosis-categories", new { code = "NDD", nameAr = "النمائية", nameEn = "Neurodevelopmental" }));
        Guid child = Id(await CreateAsync(ahmed, "diagnosis-categories", new { code = "ASD-CAT", nameAr = "طيف", nameEn = "Autism spectrum", parentId = root }));
        HttpResponseMessage cycle = await ahmed.PutAsJsonAsync(TestApi.Url($"{Api}/diagnosis-categories/{root}"), new { nameAr = "النمائية", nameEn = "Neurodevelopmental", parentId = child });
        Assert.Equal(HttpStatusCode.BadRequest, cycle.StatusCode);

        HttpResponseMessage noCode = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/diagnoses"),
            new { code = "ASD", nameAr = "اضطراب طيف التوحد", nameEn = "Autism spectrum disorder", parentId = child, attributes = new { classificationSystem = "ICD11" } });
        Assert.Equal(HttpStatusCode.BadRequest, noCode.StatusCode);
        await CreateAsync(ahmed, "diagnoses", new
        {
            code = "ASD", nameAr = "اضطراب طيف التوحد", nameEn = "Autism spectrum disorder", parentId = child,
            attributes = new { classificationSystem = "ICD11", classificationCode = "6A02" },
        });
        JsonElement list = await (await ahmed.GetAsync(TestApi.Url($"{Api}/diagnoses?classificationSystem=icd11&ancestorId={root}"))).ReadAsync<JsonElement>();
        Assert.Equal(1, list.GetProperty("totalCount").GetInt32());
    }
}
