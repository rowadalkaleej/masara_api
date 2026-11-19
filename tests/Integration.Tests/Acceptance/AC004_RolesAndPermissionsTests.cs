using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.Acceptance;

/// <summary>AC-004: administrators can create roles and assign permissions.</summary>
public sealed class AC004_RolesAndPermissionsTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private static readonly string[] TherapistPermissions = ["organization.branches.view", "identity.users.view"];

    [Fact]
    public async Task Ahmed_CreatesSpeechTherapist_AndMohamedGetsItsPermissionsInRiyadhOnly()
    {
        using HttpClient ahmed = await AhmedAsync();
        HttpResponseMessage created = await ahmed.PostAsJsonAsync(TestApi.Url("/api/v1/identity/roles"), new
        {
            nameAr = "أخصائي نطق",
            nameEn = "Speech Therapist",
            level = "branch",
            permissions = TherapistPermissions,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Guid roleId = (await created.ReadAsync<JsonElement>()).GetProperty("id").GetGuid();

        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(ahmed, mohamedId, roleId, Riyadh)).StatusCode);

        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        Assert.Contains("identity.users.view", await PermissionsAsync(mohamed));
        mohamed.WorkIn(Dammam);
        Assert.DoesNotContain("identity.users.view", await PermissionsAsync(mohamed));
    }
}
