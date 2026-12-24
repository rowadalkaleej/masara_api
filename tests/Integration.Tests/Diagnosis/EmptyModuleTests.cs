using System.Net;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Diagnosis;

/// <summary>The first Diagnosis design is retired: its endpoints, tables, permissions and message templates are gone,
/// and the module stays registered as an empty shell (<see cref="HostSmokeTests"/>).</summary>
public sealed class EmptyModuleTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Theory]
    [InlineData("home")]
    [InlineData("categories")]
    [InlineData("diagnoses")]
    [InlineData("core-metrics")]
    [InlineData("disciplines")]
    [InlineData("evaluations/my-tasks")]
    [InlineData("students/0198f000-0000-7000-8000-000000000001/care-team")]
    [InlineData("students/0198f000-0000-7000-8000-000000000001/evaluations")]
    public async Task OldEndpoints_AreNotFound(string path)
    {
        using HttpClient ahmed = await AhmedAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await ahmed.GetAsync(TestApi.Url($"/api/v1/diagnosis/{path}"))).StatusCode);
    }

    [Fact]
    public async Task NoOldTablePermissionOrTemplate_IsLeft()
    {
        Assert.Equal(0L, await Factory.ScalarAsync<long>("select count(*) from information_schema.tables where table_schema = 'diagnosis'"));
        Assert.Equal(0L, await Factory.ScalarAsync<long>("select count(*) from identity.role_permissions where \"PermissionCode\" like 'diagnosis.%'"));
        Assert.Equal(0L, await Factory.ScalarAsync<long>("select count(*) from identity.system_role_default_grants where \"PermissionCode\" like 'diagnosis.%'"));
        Assert.Equal(0L, await Factory.ScalarAsync<long>("select count(*) from notifications.templates where \"Key\" like 'diagnosis.%'"));
    }
}
