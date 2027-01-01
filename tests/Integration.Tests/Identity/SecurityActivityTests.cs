using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Jobs;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Identity;

/// <summary>B6: the security activity list (BR-IAM-006), its scope filter, retention, and the audit list.</summary>
[Collection(ApiCollection.Name)]
public sealed class SecurityActivityTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Events = "/api/v1/identity/security-events";

    private Guid riyadh;
    private Guid dammam;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        riyadh = await factory.BranchIdAsync("RUH");
        dammam = await factory.BranchIdAsync("DMM");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task TrackedActions_EachRecordActorTimeTargetAndScope()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        Guid ahmedId = await factory.UserIdAsync(ApiFactory.Ahmed);
        Guid mohamedId = await factory.UserIdAsync(ApiFactory.Mohamed);
        Guid teacher = await factory.RoleIdAsync("teacher");
        await factory.SetNameEnAsync(ApiFactory.Mohamed, "Mohamed in English");

        await ahmed.PostAsJsonAsync(TestApi.Url($"/api/v1/identity/users/{mohamedId}/access"), new { roleId = teacher, branchId = riyadh });

        JsonElement page = await (await ahmed.GetAsync(TestApi.Url($"{Events}?type=roleAssigned&userId={mohamedId}"))).ReadAsync<JsonElement>();
        JsonElement assigned = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(ahmedId, assigned.GetProperty("actorUserId").GetGuid());
        Assert.Equal("Ahmed Al-Harbi", assigned.GetProperty("actorName").GetString());
        Assert.Equal("Mohamed Al-Otaibi", assigned.GetProperty("targetName").GetString());
        // Ahmed has no English name.
        Assert.Equal((null, "Mohamed in English"), (assigned.GetProperty("actorNameEn").GetString(), assigned.GetProperty("targetNameEn").GetString()));
        Assert.Equal("branch", assigned.GetProperty("scopeType").GetString());
        Assert.Equal(riyadh, assigned.GetProperty("scopeId").GetGuid());
        Assert.True(assigned.GetProperty("occurredAt").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddMinutes(-5));

        JsonElement signIns = await (await ahmed.GetAsync(TestApi.Url($"{Events}?type=loginSucceeded&userId={ahmedId}"))).ReadAsync<JsonElement>();
        Assert.Equal(1, signIns.GetProperty("totalCount").GetInt32());

        HttpResponseMessage badType = await ahmed.GetAsync(TestApi.Url($"{Events}?type=nonsense"));
        Assert.Equal(HttpStatusCode.BadRequest, badType.StatusCode);

        JsonElement types = await (await ahmed.GetAsync(TestApi.Url($"{Events}/types"))).ReadAsync<JsonElement>();
        Assert.Contains("passwordResetRequested", types.EnumerateArray().Select(t => t.GetString()));
    }

    [Fact]
    public async Task BranchManager_SeesOnlyTheirBranchActivity()
    {
        // Mohamed signs in (an unscoped event about a Riyadh user); Ahmed assigns a role in Dammam only.
        using HttpClient mohamed = await factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        Guid mohamedId = await factory.UserIdAsync(ApiFactory.Mohamed);
        Guid teacher = await factory.RoleIdAsync("teacher");
        await ahmed.PostAsJsonAsync(TestApi.Url($"/api/v1/identity/users/{mohamedId}/access"), new { roleId = teacher, branchId = dammam });

        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);
        JsonElement page = await (await sara.GetAsync(TestApi.Url($"{Events}?pageSize=100"))).ReadAsync<JsonElement>();
        JsonElement[] items = [.. page.GetProperty("items").EnumerateArray()];

        Assert.Contains(items, e => e.GetProperty("type").GetString() == "loginSucceeded" && e.GetProperty("targetUserId").GetGuid() == mohamedId);
        Assert.DoesNotContain(items, e => e.GetProperty("scopeId").ValueKind == JsonValueKind.String && e.GetProperty("scopeId").GetGuid() == dammam);
        Assert.DoesNotContain(items, e => e.GetProperty("targetEmail").GetString() == ApiFactory.Ahmed.ToUpperInvariant());

        using HttpClient mohamedInRiyadh = await factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, riyadh);
        Assert.Equal(HttpStatusCode.Forbidden, (await mohamedInRiyadh.GetAsync(TestApi.Url(Events))).StatusCode);
    }

    [Fact]
    public async Task Retention_DeletesOnlyEventsOlderThanTheSetting()
    {
        using HttpClient first = await factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        factory.Clock.Advance(TimeSpan.FromDays(300));
        using HttpClient anonymous = factory.CreateClient();
        await anonymous.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/forgot-password"), new { email = "nobody@masara.test" });
        long before = await factory.ScalarAsync<long>("select count(*) from identity.security_events");

        factory.Clock.Advance(TimeSpan.FromDays(100));
        await RunJobAsync("identity.security-event-retention");

        long after = await factory.ScalarAsync<long>("select count(*) from identity.security_events");
        Assert.Equal(1L, after);
        Assert.True(before > after);
        Assert.Equal("PasswordResetRequested", await factory.ScalarAsync<string>("select \"Type\" from identity.security_events"));
    }

    [Fact]
    public async Task AuditList_IsCompanyWide()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        Guid mohamedId = await factory.UserIdAsync(ApiFactory.Mohamed);
        await ahmed.PutAsJsonAsync(TestApi.Url($"/api/v1/identity/users/{mohamedId}"),
            new { fullName = "Mohamed O.", email = ApiFactory.Mohamed });

        JsonElement page = await (await ahmed.GetAsync(TestApi.Url($"/api/v1/audit?entity=ApplicationUser&entityId={mohamedId}"))).ReadAsync<JsonElement>();
        JsonElement entry = page.GetProperty("items")[0];
        Assert.Equal("Update", entry.GetProperty("action").GetString());
        Assert.Contains("FullName", entry.GetProperty("changedColumns").EnumerateArray().Select(c => c.GetString()));

        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);
        HttpResponseMessage refused = await sara.GetAsync(TestApi.Url("/api/v1/audit"));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("identity.audit.organization_wide_only", await refused.CodeAsync());
    }

    private async Task RunJobAsync(string name)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetServices<IPeriodicJob>().Single(j => j.Name == name).RunAsync(CancellationToken.None);
    }
}
