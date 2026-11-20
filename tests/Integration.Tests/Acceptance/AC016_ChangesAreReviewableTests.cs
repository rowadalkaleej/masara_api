using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.Acceptance;

/// <summary>AC-016: administrative and configuration changes are recorded and can be reviewed by authorized users:
/// the audit trail, Security Activity and Settings History.</summary>
public sealed class AC016_ChangesAreReviewableTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task AhmedReviews_AnAdministrativeChange_ASecurityEvent_AndASettingChange()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);

        HttpResponseMessage user = await ahmed.GetAsync(TestApi.Url($"/api/v1/identity/users/{mohamedId}"));
        HttpRequestMessage update = new(HttpMethod.Put, TestApi.Url($"/api/v1/identity/users/{mohamedId}"))
        {
            Content = JsonContent.Create(new { fullName = "Mohamed Al-Otaibi Jr", email = ApiFactory.Mohamed }),
        };
        update.Headers.IfMatch.Add(user.Headers.ETag!);
        Assert.Equal(HttpStatusCode.OK, (await ahmed.SendAsync(update)).StatusCode);
        await SetAsync(ahmed, $"localization.defaultLanguage/branches/{Jeddah}", "en");

        JsonElement audit = await (await ahmed.GetAsync(TestApi.Url($"/api/v1/audit?entity=ApplicationUser&entityId={mohamedId}"))).ReadAsync<JsonElement>();
        Assert.True(audit.GetProperty("totalCount").GetInt32() >= 1);

        JsonElement events = await (await ahmed.GetAsync(TestApi.Url("/api/v1/identity/security-events"))).ReadAsync<JsonElement>();
        Assert.Contains(events.GetProperty("items").EnumerateArray(), e => e.GetProperty("type").GetString() == "loginSucceeded");

        JsonElement history = await (await ahmed.GetAsync(TestApi.Url($"/api/v1/configuration/history?branchId={Jeddah}"))).ReadAsync<JsonElement>();
        JsonElement change = history.GetProperty("items")[0];
        Assert.Equal("localization.defaultLanguage", change.GetProperty("key").GetString());
        Assert.Equal("en", change.GetProperty("newValue").GetString());
        Assert.Equal(ApiFactory.Ahmed, change.GetProperty("changedByEmail").GetString());

        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        Assert.Equal(HttpStatusCode.Forbidden, (await mohamed.GetAsync(TestApi.Url("/api/v1/configuration/history"))).StatusCode);
    }
}
