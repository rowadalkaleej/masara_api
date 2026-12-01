using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.EducationalFoundation;

/// <summary>Grade subjects by term (plans/grade-subject-terms): a subject is added to a grade from a term and removed
/// from a later term, and earlier terms keep it.</summary>
public sealed class GradeSubjectTermsTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Api = "/api/v1/education";

    private static async Task<JsonElement> SendAsync(HttpClient client, HttpMethod method, string url, object? body, HttpStatusCode expected)
    {
        using HttpRequestMessage request = new(method, TestApi.Url(url)) { Content = body is null ? null : JsonContent.Create(body) };
        HttpResponseMessage response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{method} {url}: {(int)response.StatusCode} {text}");
        return text.Length == 0 ? default : JsonElement.Parse(text);
    }

    private static async Task<Guid> CreateAsync(HttpClient client, string url, object body) =>
        (await SendAsync(client, HttpMethod.Post, url, body, HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private static JsonElement Item(JsonElement items, Guid gradeId, Guid subjectId) =>
        items.EnumerateArray().Single(i => i.GetProperty("gradeId").GetGuid() == gradeId && i.GetProperty("subjectId").GetGuid() == subjectId);

    private static bool Active(JsonElement items, Guid gradeId, Guid subjectId) =>
        items.EnumerateArray().Any(i => i.GetProperty("gradeId").GetGuid() == gradeId && i.GetProperty("subjectId").GetGuid() == subjectId
            && i.GetProperty("isActive").GetBoolean());

    [Fact]
    public async Task ASubjectRemovedNextTerm_StaysInTheEarlierTerm()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid stage = await CreateAsync(ahmed, $"{Api}/stages", new { code = "PRI", nameAr = "الابتدائية", nameEn = "Primary" });
        Guid g1 = await CreateAsync(ahmed, $"{Api}/grades", new { code = "G1", nameAr = "الأول", nameEn = "Grade 1", parentId = stage });
        Guid g2 = await CreateAsync(ahmed, $"{Api}/grades", new { code = "G2", nameAr = "الثاني", nameEn = "Grade 2", parentId = stage });
        Guid math = await CreateAsync(ahmed, $"{Api}/subjects", new { code = "MATH", nameAr = "الرياضيات", nameEn = "Mathematics" });
        Guid art = await CreateAsync(ahmed, $"{Api}/subjects", new { code = "ART", nameAr = "الفنية", nameEn = "Art" });
        Guid year = await CreateAsync(ahmed, $"{Api}/academic-years", new { nameAr = "2026/2027", nameEn = "2026/2027", startDate = "2026-08-30", endDate = "2027-06-20" });
        Guid t1 = (await SendAsync(ahmed, HttpMethod.Post, $"{Api}/academic-years/{year}/terms",
            new { nameAr = "الفصل الأول", nameEn = "Term 1", startDate = "2026-08-30", endDate = "2027-01-10" }, HttpStatusCode.OK)).GetProperty("id").GetGuid();
        Guid t2 = (await SendAsync(ahmed, HttpMethod.Post, $"{Api}/academic-years/{year}/terms",
            new { nameAr = "الفصل الثاني", nameEn = "Term 2", startDate = "2027-01-17", endDate = "2027-06-20" }, HttpStatusCode.OK)).GetProperty("id").GetGuid();

        JsonElement terms = await SendAsync(ahmed, HttpMethod.Get, $"{Api}/grade-subjects/terms", null, HttpStatusCode.OK);
        Assert.Equal([t1, t2], terms.EnumerateArray().Select(t => t.GetProperty("id").GetGuid()));
        Assert.Single(terms.EnumerateArray(), t => t.GetProperty("isCurrent").GetBoolean());

        // Term 1: Grade 1 has Math and Art. Term 2: Art is removed; Math, unchanged, is left alone.
        await SendAsync(ahmed, HttpMethod.Put, $"{Api}/grade-subjects/grades/{g1}?termId={t1}",
            new[] { new { subjectId = math, requirement = (string?)"Mandatory" }, new { subjectId = art, requirement = (string?)"Elective" } }, HttpStatusCode.OK);
        await SendAsync(ahmed, HttpMethod.Put, $"{Api}/grade-subjects/grades/{g1}?termId={t2}",
            new[] { new { subjectId = math, requirement = (string?)"Mandatory" }, new { subjectId = art, requirement = (string?)null } }, HttpStatusCode.OK);

        JsonElement inT1 = await SendAsync(ahmed, HttpMethod.Get, $"{Api}/grade-subjects?gradeId={g1}&termId={t1}", null, HttpStatusCode.OK);
        JsonElement inT2 = await SendAsync(ahmed, HttpMethod.Get, $"{Api}/grade-subjects?gradeId={g1}&termId={t2}", null, HttpStatusCode.OK);
        Assert.True(Active(inT1, g1, art));
        Assert.Equal("Elective", Item(inT1, g1, art).GetProperty("requirement").GetString());
        Assert.False(Active(inT2, g1, art));
        Assert.True(Active(inT2, g1, math));
        JsonElement artPeriod = Item(inT2, g1, art).GetProperty("periods").EnumerateArray().Single();
        Assert.Equal(t1, artPeriod.GetProperty("startTermId").GetGuid());
        Assert.Equal(t2, artPeriod.GetProperty("endTermId").GetGuid());
        Assert.Single(Item(inT2, g1, math).GetProperty("periods").EnumerateArray());

        // Undoing the removal in the same term reopens the same period instead of adding a second one.
        await SendAsync(ahmed, HttpMethod.Put, $"{Api}/grade-subjects/grades/{g1}?termId={t2}", new[] { new { subjectId = art, requirement = "Elective" } }, HttpStatusCode.OK);
        JsonElement reopened = await SendAsync(ahmed, HttpMethod.Get, $"{Api}/grade-subjects?gradeId={g1}", null, HttpStatusCode.OK);
        Assert.True(Item(reopened, g1, art).GetProperty("isActive").GetBoolean());
        Assert.Equal(JsonValueKind.Null, Item(reopened, g1, art).GetProperty("periods").EnumerateArray().Single().GetProperty("endTermId").ValueKind);

        // By subject: from Term 2, Math moves from Grade 1 to Grade 2. Term 1 still shows Math in Grade 1 only.
        await SendAsync(ahmed, HttpMethod.Put, $"{Api}/grade-subjects/subjects/{math}?termId={t2}",
            new[] { new { gradeId = g1, requirement = (string?)null }, new { gradeId = g2, requirement = (string?)"Mandatory" } }, HttpStatusCode.OK);
        JsonElement mathT1 = await SendAsync(ahmed, HttpMethod.Get, $"{Api}/grade-subjects?subjectId={math}&termId={t1}", null, HttpStatusCode.OK);
        JsonElement mathT2 = await SendAsync(ahmed, HttpMethod.Get, $"{Api}/grade-subjects?subjectId={math}&termId={t2}", null, HttpStatusCode.OK);
        Assert.True(Active(mathT1, g1, math));
        Assert.False(Active(mathT1, g2, math));
        Assert.False(Active(mathT2, g1, math));
        Assert.True(Active(mathT2, g2, math));

        // A change in Term 1 replaces what was planned from then on.
        await SendAsync(ahmed, HttpMethod.Put, $"{Api}/grade-subjects/grades/{g1}?termId={t1}", new[] { new { subjectId = math, requirement = "Elective" } }, HttpStatusCode.OK);
        JsonElement rewritten = await SendAsync(ahmed, HttpMethod.Get, $"{Api}/grade-subjects?gradeId={g1}&termId={t2}", null, HttpStatusCode.OK);
        Assert.True(Active(rewritten, g1, math));
        JsonElement only = Item(rewritten, g1, math).GetProperty("periods").EnumerateArray().Single();
        Assert.Equal("Elective", only.GetProperty("requirement").GetString());

        // Terms in use cannot be deleted; an unknown term is refused.
        HttpResponseMessage delete = await ahmed.DeleteAsync(TestApi.Url($"{Api}/terms/{t2}"));
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
        Assert.Equal("education.terms.in_use", await delete.CodeAsync());
        HttpResponseMessage unknown = await ahmed.PutAsJsonAsync(TestApi.Url($"{Api}/grade-subjects/grades/{g1}?termId={Guid.NewGuid()}"),
            new[] { new { subjectId = art, requirement = "Mandatory" } });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal("education.grade_subjects.term_invalid", await unknown.CodeAsync());

        // Teachers without manage rights cannot change the matrix.
        using HttpClient sara = await SaraAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await sara.PutAsJsonAsync(TestApi.Url($"{Api}/grade-subjects/subjects/{math}"), Array.Empty<object>())).StatusCode);
    }
}
