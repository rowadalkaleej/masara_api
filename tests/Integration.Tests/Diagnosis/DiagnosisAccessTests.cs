using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;
using static Integration.Tests.Diagnosis.DiagnosisDefinitionTests;

namespace Integration.Tests.Diagnosis;

/// <summary>Plan A9 permission sweep (§6): every Diagnosis route refused to the anonymous and to a parent; the staff
/// routes that change the catalogue refused to a teacher; nothing changed afterwards. Made-up data.</summary>
public sealed class DiagnosisAccessTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string FatherPassword = "Father-Pass-2026!";

    /// <summary>The catalogue routes that only <c>diagnosis.definitions.manage</c> (or review) may call.</summary>
    private static (HttpMethod Method, string Url)[] CatalogueWrites(Guid id) =>
    [
        (HttpMethod.Post, $"{Dx}/categories"),
        (HttpMethod.Put, $"{Dx}/categories/{id}"),
        (HttpMethod.Post, $"{Dx}/categories/{id}/status"),
        (HttpMethod.Post, $"{Dx}/categories/{id}/review"),
        (HttpMethod.Delete, $"{Dx}/categories/{id}"),
        (HttpMethod.Post, $"{Dx}/categories/order"),
        (HttpMethod.Post, $"{Dx}/diagnoses"),
        (HttpMethod.Put, $"{Dx}/diagnoses/{id}"),
        (HttpMethod.Post, $"{Dx}/diagnoses/{id}/status"),
        (HttpMethod.Post, $"{Dx}/diagnoses/{id}/review"),
        (HttpMethod.Delete, $"{Dx}/diagnoses/{id}"),
        (HttpMethod.Put, $"{Dx}/diagnoses/{id}/metrics"),
        (HttpMethod.Put, $"{Dx}/core-metrics"),
    ];

    /// <summary>Every staff route (method, url) with made-up ids where the route needs one.</summary>
    private static (HttpMethod Method, string Url)[] StaffRoutes(Guid branch, Guid student, Guid id) =>
    [
        .. CatalogueWrites(id),
        (HttpMethod.Get, $"{Dx}/categories"),
        (HttpMethod.Get, $"{Dx}/diagnoses"),
        (HttpMethod.Get, $"{Dx}/diagnoses/lookup"),
        (HttpMethod.Get, $"{Dx}/diagnoses/{id}"),
        (HttpMethod.Get, $"{Dx}/noor-categories"),
        (HttpMethod.Get, $"{Dx}/instruments"),
        (HttpMethod.Get, $"{Dx}/diagnoses/{id}/metrics"),
        (HttpMethod.Get, $"{Dx}/core-metrics"),
        (HttpMethod.Get, $"{Dx}/metric-bank"),
        (HttpMethod.Get, $"{Dx}/metric-options"),
        (HttpMethod.Get, $"{Dx}/students/{student}/rights"),
        (HttpMethod.Get, $"{Dx}/students/{student}/care-team"),
        (HttpMethod.Post, $"{Dx}/students/{student}/care-team"),
        (HttpMethod.Delete, $"{Dx}/students/{student}/care-team/{id}"),
        (HttpMethod.Post, $"{Dx}/students/{student}/care-team/fill-from-teaching"),
        (HttpMethod.Get, $"{Dx}/students/{student}/care-team/candidates"),
        (HttpMethod.Get, $"{Dx}/students/{student}/diagnoses"),
        (HttpMethod.Get, $"{Dx}/students/{student}/diagnoses/{id}"),
        (HttpMethod.Post, $"{Dx}/students/{student}/diagnoses"),
        (HttpMethod.Put, $"{Dx}/students/{student}/diagnoses/{id}"),
        (HttpMethod.Post, $"{Dx}/students/{student}/diagnoses/{id}/status"),
        (HttpMethod.Post, $"{Dx}/students/{student}/diagnoses/{id}/primary"),
        (HttpMethod.Post, $"{Dx}/students/{student}/diagnoses/{id}/reevaluate"),
        (HttpMethod.Delete, $"{Dx}/students/{student}/diagnoses/{id}"),
        (HttpMethod.Get, $"{Dx}/students/{student}/diagnoses/{id}/attachments/{id}"),
        (HttpMethod.Delete, $"{Dx}/students/{student}/diagnoses/{id}/attachments/{id}"),
        (HttpMethod.Get, $"{Dx}/students/{student}/disability-profile"),
        (HttpMethod.Put, $"{Dx}/students/{student}/disability-profile"),
        (HttpMethod.Get, $"{Dx}/branches/{branch}/reports/students"),
        (HttpMethod.Get, $"{Dx}/branches/{branch}/reports/reevaluation-due"),
        (HttpMethod.Get, $"{Dx}/students/{student}/evaluations"),
        (HttpMethod.Post, $"{Dx}/students/{student}/evaluations"),
        (HttpMethod.Get, $"{Dx}/evaluations/my-tasks"),
        (HttpMethod.Get, $"{Dx}/evaluations/{id}"),
        (HttpMethod.Post, $"{Dx}/evaluations/{id}/items"),
        (HttpMethod.Delete, $"{Dx}/evaluations/{id}/items/{id}"),
        (HttpMethod.Put, $"{Dx}/evaluations/{id}/sections/{id}/assignee"),
        (HttpMethod.Put, $"{Dx}/evaluations/{id}/sections/{id}"),
        (HttpMethod.Post, $"{Dx}/evaluations/{id}/sections/{id}/submit"),
        (HttpMethod.Post, $"{Dx}/evaluations/{id}/sections/{id}/return"),
        (HttpMethod.Put, $"{Dx}/evaluations/{id}/decisions"),
        (HttpMethod.Post, $"{Dx}/evaluations/{id}/approve"),
        (HttpMethod.Post, $"{Dx}/evaluations/{id}/cancel"),
        (HttpMethod.Get, $"{Dx}/evaluations/{id}/comparison"),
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
    public async Task EveryRoute_IsRefusedToTheAnonymous_AndToAParent_AndTheCatalogueToATeacher()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        DxWorld w = await DxWorld.CreateAsync(ahmed, sara, Riyadh, Jeddah);
        Guid id = w.AsdId;
        (HttpMethod Method, string Url)[] routes = StaffRoutes(Riyadh, w.StudentA, id);

        HttpClient anonymous = Factory.CreateClient();
        foreach ((HttpMethod method, string url) in routes)
        {
            Assert.True(HttpStatusCode.Unauthorized == (await SendAsync(anonymous, method, url)).StatusCode, $"anonymous {method} {url}");
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(TestApi.Url($"{Dx}/my-children/{w.StudentA}/diagnoses"))).StatusCode);

        // A teacher reads the catalogue but changes none of it.
        using HttpClient noura = await w.School.NouraAsync(Factory, Riyadh);
        Assert.Equal(HttpStatusCode.OK, (await noura.GetAsync(TestApi.Url($"{Dx}/diagnoses"))).StatusCode);
        foreach ((HttpMethod method, string url) in CatalogueWrites(id))
        {
            HttpStatusCode status = (await SendAsync(noura, method, url)).StatusCode;
            Assert.True(status is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, $"teacher {method} {url}: {status}");
        }

        // The parent reaches only the parent area of their own child.
        using HttpClient father = await FatherAsync("1700000001");
        Assert.Equal(HttpStatusCode.OK, (await father.GetAsync(TestApi.Url($"{Dx}/my-children/{w.StudentA}/diagnoses"))).StatusCode);
        foreach ((HttpMethod method, string url) in routes)
        {
            HttpStatusCode status = (await SendAsync(father, method, url)).StatusCode;
            Assert.True(status is HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.BadRequest, $"parent {method} {url}: {status}");
        }

        // Nothing changed.
        JsonElement asd = await (await ahmed.GetAsync(TestApi.Url($"{Dx}/diagnoses/{id}"))).ReadAsync<JsonElement>();
        Assert.Equal(w.Asd.GetProperty("version").GetRawText(), asd.GetProperty("version").GetRawText());
        Assert.Equal(0, (await (await ahmed.GetAsync(TestApi.Url($"{Dx}/students/{w.StudentA}/diagnoses"))).ReadAsync<JsonElement>()).GetArrayLength());
    }

    private async Task<HttpClient> FatherAsync(string idNumber)
    {
        string email = $"g{idNumber}@parents.test";
        string phone = "058" + idNumber[^7..];
        string token = await Factory.Emails.WaitForTokenAsync(email);
        HttpClient anonymous = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.NoContent, (await anonymous.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/reset-password"),
            new { token, newPassword = FatherPassword })).StatusCode);
        HttpResponseMessage login = await anonymous.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/login/phone"), new { phone, password = FatherPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        HttpClient client = Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await login.ReadAsync<JsonElement>()).GetProperty("accessToken").GetString());
        return client;
    }
}
