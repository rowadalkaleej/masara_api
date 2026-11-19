using System.Net;

namespace Integration.Tests.Acceptance;

/// <summary>AC-003: a user can authenticate and access the platform functions they are authorized for.</summary>
public sealed class AC003_AuthenticateTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task Mohamed_SignsIn_UsesWhatHeMay_IsRefusedTheRest_AndSignsOut()
    {
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);

        Assert.Equal(HttpStatusCode.OK, (await mohamed.GetAsync(TestApi.Url("/api/v1/organization/branches"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mohamed.GetAsync(TestApi.Url("/api/v1/identity/roles"))).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await mohamed.PostAsync(TestApi.Url("/api/v1/identity/auth/logout"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await mohamed.GetAsync(TestApi.Url("/api/v1/identity/me"))).StatusCode);
    }

    [Fact]
    public async Task WrongPassword_IsRefused_WithoutSayingWhetherTheAccountExists()
    {
        using HttpClient anonymous = Factory.CreateClient();

        HttpResponseMessage known = await anonymous.PostAsync(TestApi.Url(TestApi.Login),
            System.Net.Http.Json.JsonContent.Create(new { email = ApiFactory.Mohamed, password = "wrong-Pass1!" }));
        HttpResponseMessage unknown = await anonymous.PostAsync(TestApi.Url(TestApi.Login),
            System.Net.Http.Json.JsonContent.Create(new { email = "nobody@masara.test", password = "wrong-Pass1!" }));

        Assert.Equal(HttpStatusCode.Unauthorized, known.StatusCode);
        Assert.Equal(await known.CodeAsync(), await unknown.CodeAsync());
    }
}
