using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.Students;

/// <summary>
/// The education data the student tests need: an active year whose second term is the current one, Grade 1 (Math,
/// Science) and Grade 2 (Math), a programme for Grade 1, groups 1A and 1B in Riyadh, 2A in Riyadh and 1J in Jeddah,
/// and a teacher (Noura) in Riyadh.
/// </summary>
internal sealed record SchoolWorld(
    Guid Year, Guid T1, Guid T2, Guid T3, Guid G1, Guid G2, Guid Math, Guid Science, Guid Program,
    Guid G1Math, Guid G1Science, Guid G2Math, Guid GroupA, Guid GroupB, Guid Group2A, Guid GroupJ, Guid Noura, string NouraPassword)
{
    private const string Api = "/api/v1/education";

    internal static async Task<JsonElement> SendAsync(HttpClient client, HttpMethod method, string url, object? body, HttpStatusCode expected)
    {
        using HttpRequestMessage request = new(method, TestApi.Url(url)) { Content = body is null ? null : JsonContent.Create(body) };
        HttpResponseMessage response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{method} {url}: {(int)response.StatusCode} {text}");
        return text.Length == 0 ? default : JsonElement.Parse(text);
    }

    /// <summary>Signs Noura in, changing her temporary password first.</summary>
    public async Task<HttpClient> NouraAsync(ApiFactory factory, Guid branchId)
    {
        const string fresh = "Fresh#2026-pass";
        using (HttpClient first = await factory.SignInAsync("noura@demo.masara.local", NouraPassword))
        {
            await first.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/change-password"), new { currentPassword = NouraPassword, newPassword = fresh });
        }

        return await factory.SignInAsync("noura@demo.masara.local", fresh, branchId);
    }

    private static async Task<Guid> CreateAsync(HttpClient client, string url, object body) =>
        (await SendAsync(client, HttpMethod.Post, url, body, HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private static string D(int days) => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public static async Task<SchoolWorld> CreateAsync(HttpClient ahmed, Guid riyadh, Guid jeddah)
    {
        Guid stage = await CreateAsync(ahmed, $"{Api}/stages", new { code = "PRI", nameAr = "الابتدائية", nameEn = "Primary" });
        Guid g1 = await CreateAsync(ahmed, $"{Api}/grades", new { code = "G1", nameAr = "الأول", nameEn = "Grade 1", parentId = stage });
        Guid g2 = await CreateAsync(ahmed, $"{Api}/grades", new { code = "G2", nameAr = "الثاني", nameEn = "Grade 2", parentId = stage });
        Guid math = await CreateAsync(ahmed, $"{Api}/subjects", new { code = "MATH", nameAr = "الرياضيات", nameEn = "Mathematics" });
        Guid science = await CreateAsync(ahmed, $"{Api}/subjects", new { code = "SCI", nameAr = "العلوم", nameEn = "Science" });
        Guid program = await CreateAsync(ahmed, $"{Api}/programs", new
        {
            code = "INT", nameAr = "الدمج", nameEn = "Inclusion", links = new { stages = new[] { stage }, grades = new[] { g1 } },
        });

        Guid year = await CreateAsync(ahmed, $"{Api}/academic-years", new { nameAr = "العام الحالي", nameEn = "This year", startDate = D(-120), endDate = D(200) });
        async Task<Guid> Term(string name, int from, int to) => (await SendAsync(ahmed, HttpMethod.Post, $"{Api}/academic-years/{year}/terms",
            new { nameAr = name, nameEn = name, startDate = D(from), endDate = D(to) }, HttpStatusCode.OK)).GetProperty("id").GetGuid();
        Guid t1 = await Term("T1", -120, -60);
        Guid t2 = await Term("T2", -50, 60);
        Guid t3 = await Term("T3", 70, 200);
        await SendAsync(ahmed, HttpMethod.Post, $"{Api}/academic-years/{year}/activate", new { }, HttpStatusCode.OK);

        await SendAsync(ahmed, HttpMethod.Put, $"{Api}/grade-subjects/grades/{g1}?termId={t1}",
            new[] { new { subjectId = math, requirement = "Mandatory" }, new { subjectId = science, requirement = "Mandatory" } }, HttpStatusCode.OK);
        await SendAsync(ahmed, HttpMethod.Put, $"{Api}/grade-subjects/grades/{g2}?termId={t1}", new[] { new { subjectId = math, requirement = "Mandatory" } }, HttpStatusCode.OK);
        JsonElement links = await SendAsync(ahmed, HttpMethod.Get, $"{Api}/grade-subjects", null, HttpStatusCode.OK);
        Guid Link(Guid grade, Guid subject) => links.EnumerateArray()
            .Single(l => l.GetProperty("gradeId").GetGuid() == grade && l.GetProperty("subjectId").GetGuid() == subject).GetProperty("id").GetGuid();

        Guid groupA = await CreateAsync(ahmed, $"{Api}/branches/{riyadh}/groups", new { academicYearId = year, code = "1A", nameAr = "الأول أ", nameEn = "1A", gradeId = g1 });
        Guid groupB = await CreateAsync(ahmed, $"{Api}/branches/{riyadh}/groups", new { academicYearId = year, code = "1B", nameAr = "الأول ب", nameEn = "1B", gradeId = g1 });
        Guid group2A = await CreateAsync(ahmed, $"{Api}/branches/{riyadh}/groups", new { academicYearId = year, code = "2A", nameAr = "الثاني أ", nameEn = "2A", gradeId = g2 });
        Guid groupJ = await CreateAsync(ahmed, $"{Api}/branches/{jeddah}/groups", new { academicYearId = year, code = "1J", nameAr = "الأول ج", nameEn = "1J", gradeId = g1 });

        JsonElement teacher = await SendAsync(ahmed, HttpMethod.Post, $"{Api}/branches/{riyadh}/teachers", new
        {
            person = new { fullName = "نورة", email = "noura@demo.masara.local" },
            specialization = new { subjectIds = new[] { math, science }, gradeIds = new[] { g1, g2 } },
            sendInvitation = false,
        }, HttpStatusCode.Created);

        return new SchoolWorld(year, t1, t2, t3, g1, g2, math, science, program, Link(g1, math), Link(g1, science), Link(g2, math),
            groupA, groupB, group2A, groupJ, teacher.GetProperty("userId").GetGuid(), teacher.GetProperty("temporaryPassword").GetString()!);
    }
}
