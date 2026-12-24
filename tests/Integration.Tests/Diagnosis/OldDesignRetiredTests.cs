using System.Net;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Diagnosis;

/// <summary>The first Diagnosis design is retired: its endpoints, tables, permissions and message templates are gone,
/// and nothing of the new design uses their names.</summary>
public sealed class OldDesignRetiredTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string OldPermissions = "^diagnosis\\.(definitions|records|attachments|care_team|evaluations)\\.";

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
        Assert.Equal(0L, await Factory.ScalarAsync<long>("""
            select count(*) from information_schema.tables where table_schema = 'diagnosis'
                and table_name ~ '^(retired_files|seed_markers|diagnos|student_diagnos|evaluation|disabilit|disciplines|domain_disciplines|noor_|rating_|care_team|core_)'
            """));
        Assert.Equal(0L, await Factory.ScalarAsync<long>(
            "select count(*) from identity.role_permissions where \"PermissionCode\" ~ @p", ("p", OldPermissions)));
        Assert.Equal(0L, await Factory.ScalarAsync<long>(
            "select count(*) from identity.system_role_default_grants where \"PermissionCode\" ~ @p", ("p", OldPermissions)));
        Assert.Equal(0L, await Factory.ScalarAsync<long>("""
            select count(*) from notifications.templates where "Key" in ('diagnosis.section_assigned', 'diagnosis.section_returned',
                'diagnosis.evaluation_submitted', 'diagnosis.suspected_recorded', 'diagnosis.reevaluation_due',
                'diagnosis.parent_questionnaire', 'diagnosis.evaluation_shared')
            """));
    }
}
