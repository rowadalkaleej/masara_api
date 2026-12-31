using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>Students plan ST7 (backend.md "Tests"): the seeded lists, and every Students and Notifications endpoint
/// refused to the anonymous, to a read-only role and to a parent. All values are made up.</summary>
public sealed class StudentsAccessTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Students = "/api/v1/students";

    /// <summary>Every staff route, with made-up ids where the route needs one (method, url).</summary>
    private static (HttpMethod Method, string Url)[] StaffRoutes(Guid branch, Guid student) =>
    [
        (HttpMethod.Get, $"{Students}?branchId={branch}"),
        (HttpMethod.Post, Students),
        (HttpMethod.Get, $"{Students}/{student}"),
        (HttpMethod.Put, $"{Students}/{student}"),
        (HttpMethod.Put, $"{Students}/{student}/status"),
        (HttpMethod.Post, $"{Students}/{student}/suspension"),
        (HttpMethod.Post, $"{Students}/{student}/suspension/lift"),
        (HttpMethod.Get, $"{Students}/{student}/suspensions"),
        (HttpMethod.Get, $"{Students}/{student}/history"),
        (HttpMethod.Delete, $"{Students}/{student}/photo"),
        (HttpMethod.Post, $"{Students}/{student}/id-number/code"),
        (HttpMethod.Put, $"{Students}/{student}/id-number"),
        (HttpMethod.Post, $"{Students}/{student}/previous-schools"),
        (HttpMethod.Get, $"{Students}/{student}/parents"),
        (HttpMethod.Post, $"{Students}/{student}/parents"),
        (HttpMethod.Get, $"{Students}/{student}/relations"),
        (HttpMethod.Post, $"{Students}/{student}/siblings"),
        (HttpMethod.Get, $"{Students}/{student}/enrolments"),
        (HttpMethod.Post, $"{Students}/{student}/enrolments"),
        (HttpMethod.Post, $"{Students}/{student}/transfer"),
        (HttpMethod.Get, $"{Students}/branches/{branch}/parents"),
        (HttpMethod.Get, $"{Students}/{student}/results"),
        (HttpMethod.Get, $"{Students}/results/groups/{student}"),
        (HttpMethod.Get, $"{Students}/results/waiting"),
        (HttpMethod.Put, $"{Students}/score-sheets"),
        (HttpMethod.Post, $"{Students}/{student}/erasure-requests"),
        (HttpMethod.Get, $"{Students}/erasure-requests"),
        (HttpMethod.Get, $"{Students}/erasure-requests/{student}"),
        (HttpMethod.Get, $"{Students}/erasure-requests/{student}/preview"),
        (HttpMethod.Post, $"{Students}/erasure-requests/{student}/approve"),
        (HttpMethod.Post, $"{Students}/erasure-requests/{student}/refuse"),
        (HttpMethod.Post, $"{Students}/erasure-requests/{student}/extend"),
        (HttpMethod.Get, $"{Students}/erasure-holds"),
        (HttpMethod.Post, $"{Students}/{student}/erasure-hold"),
        (HttpMethod.Post, $"{Students}/{student}/erasure-hold/lift"),
        (HttpMethod.Get, $"{Students}/ended-periods"),
        (HttpMethod.Post, $"{Students}/{student}/erase"),
        (HttpMethod.Get, "/api/v1/notifications/templates"),
        (HttpMethod.Get, "/api/v1/notifications/deliveries"),
    ];

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url)
    {
        HttpRequestMessage request = new(method, TestApi.Url(url));
        if (method == HttpMethod.Post || method == HttpMethod.Put)
        {
            request.Content = JsonContent.Create(new { });
        }

        request.Headers.TryAddWithoutValidation("If-Match", "\"0\"");
        return client.SendAsync(request);
    }

    [Fact]
    public async Task TheListsAreSeeded()
    {
        using HttpClient sara = await SaraAsync();
        foreach ((string list, int atLeast) in new[] { ("nationalities", 190), ("education-levels", 8), ("mastery-levels", 4), ("general-grades", 5) })
        {
            JsonElement items = await (await sara.GetAsync(TestApi.Url($"{Students}/lists/{list}"))).ReadAsync<JsonElement>();
            Assert.True(items.GetArrayLength() >= atLeast, list);
        }
    }

    [Fact]
    public async Task EveryRoute_IsRefusedToTheAnonymous_ToAReadOnlyRole_AndToAParent()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        Guid student = (await StudentFileTests.RegisterAsync(sara, Riyadh, StudentFileTests.Student(saudi, "1600000001"))).GetProperty("id").GetGuid();
        await FamilyTests.AddGuardianAsync(sara, student,
            new { parent = FamilyTests.Father("1000000401", "0505550401", "p401@parents.test"), link = new { relation = "Father", hasAccess = true } });

        JsonElement before = await (await sara.GetAsync(TestApi.Url($"{Students}/{student}"))).ReadAsync<JsonElement>();
        HttpClient anonymous = Factory.CreateClient();
        foreach ((HttpMethod method, string url) in StaffRoutes(Riyadh, student))
        {
            Assert.True(HttpStatusCode.Unauthorized == (await SendAsync(anonymous, method, url)).StatusCode, $"anonymous {method} {url}");
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(TestApi.Url($"{Students}/my-children"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(TestApi.Url("/api/v1/notifications/me"))).StatusCode);

        // Mohamed (Specialist in Riyadh) reads the file and the relations, and changes nothing.
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        Assert.Equal(HttpStatusCode.OK, (await mohamed.GetAsync(TestApi.Url($"{Students}/{student}"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await mohamed.GetAsync(TestApi.Url($"{Students}/{student}/relations"))).StatusCode);
        object register = new { branchId = Riyadh, student = StudentFileTests.Student(saudi, "1600000009") };
        Assert.Equal(HttpStatusCode.NotFound, (await mohamed.PostAsJsonAsync(TestApi.Url(Students), register)).StatusCode);
        foreach ((HttpMethod method, string url) in StaffRoutes(Riyadh, student).Where(r => r.Method != HttpMethod.Get && r.Url != Students))
        {
            HttpStatusCode status = (await SendAsync(mohamed, method, url)).StatusCode;
            Assert.True(status is HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.BadRequest, $"specialist {method} {url}: {status}");
        }

        // The parent reaches only the Parent area and their own notifications.
        HttpClient parent = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Accepted, (await parent.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/login/phone/code"), new { phone = "0505550401" })).StatusCode);
        string code = await Factory.Console.WaitForCodeAsync("01");
        JsonElement session = await (await parent.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/login/phone/verify"), new { phone = "0505550401", code })).ReadAsync<JsonElement>();
        parent.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("accessToken").GetString());

        // Review fix (S7): the parent sees the personal file and the family record, not the staff-only parts.
        HttpResponseMessage child = await parent.GetAsync(TestApi.Url($"{Students}/my-children/{student}"));
        Assert.Equal(HttpStatusCode.OK, child.StatusCode);
        JsonElement childBody = await child.ReadAsync<JsonElement>();
        Assert.Equal("سالم", childBody.GetProperty("student").GetProperty("nameAr").GetProperty("first").GetString());
        Assert.Equal(JsonValueKind.Null, childBody.GetProperty("student").GetProperty("social").GetProperty("livesWith").ValueKind);
        Assert.Equal(JsonValueKind.Null, childBody.GetProperty("student").GetProperty("noor").GetProperty("username").ValueKind);
        Assert.Equal("الوالدين", before.GetProperty("social").GetProperty("livesWith").GetString());
        Assert.Equal(before.GetProperty("familyId").GetGuid(), childBody.GetProperty("family").GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await parent.GetAsync(TestApi.Url("/api/v1/notifications/me"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await parent.PostAsJsonAsync(TestApi.Url(Students), register)).StatusCode);
        foreach ((HttpMethod method, string url) in StaffRoutes(Riyadh, student).Where(r => r.Url != Students))
        {
            HttpStatusCode status = (await SendAsync(parent, method, url)).StatusCode;
            Assert.True(status is HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.BadRequest, $"parent {method} {url}: {status}");
        }

        // An empty body may be refused as invalid before the access check; either way nothing changed.
        JsonElement after = await (await sara.GetAsync(TestApi.Url($"{Students}/{student}"))).ReadAsync<JsonElement>();
        Assert.Equal(before.GetProperty("version").GetRawText(), after.GetProperty("version").GetRawText());
        Assert.Equal(1, (await (await sara.GetAsync(TestApi.Url($"{Students}/{student}/parents"))).ReadAsync<JsonElement>()).GetArrayLength());
        Assert.Equal(0, (await (await sara.GetAsync(TestApi.Url($"{Students}/{student}/enrolments"))).ReadAsync<JsonElement>()).GetArrayLength());
        Assert.Equal(0, (await (await sara.GetAsync(TestApi.Url($"{Students}/{student}/previous-schools"))).ReadAsync<JsonElement>()).GetArrayLength());
    }
}
