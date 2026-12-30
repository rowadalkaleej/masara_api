using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

namespace Integration.Tests;

/// <summary>What the tests of the history of one record share: who reads it, and who does not. The record is in Riyadh.</summary>
public abstract class RecordHistoryTestBase(ApiFactory factory) : AcceptanceBase(factory)
{
    protected const string ViewLog = "audit.view";

    /// <summary>It takes <c>audit.view</c> and the permission to view the record, both in Riyadh. Everybody else gets what they get for a record that they may
    /// not see, whichever branch they work in.</summary>
    /// <param name="view">The permission to view the record.</param>
    /// <param name="record">The address by which the Branch Manager of Jeddah asks for the record itself.</param>
    protected async Task AssertItTakesBothPermissionsInItsBranchAsync(HttpClient ahmed, string view, string record, Func<Guid, string> history, Guid id)
    {
        using HttpClient both = await HolderAsync(ahmed, "both", (Riyadh, [view, ViewLog]));
        Assert.Equal(HttpStatusCode.OK, (await both.GetAsync(TestApi.Url(history(id)))).StatusCode);

        using HttpClient managerOfJeddah = await StaffAsync(ahmed, "manager", "branch_manager", Jeddah);
        string hidden = await RefusalAsync(managerOfJeddah, record);
        using HttpClient onlyViews = await HolderAsync(ahmed, "views", (Riyadh, [view]));
        using HttpClient onlyAudits = await HolderAsync(ahmed, "audits", (Riyadh, [ViewLog]));
        using HttpClient auditsElsewhere = await HolderAsync(ahmed, "audits-elsewhere", (Riyadh, [view]), (Jeddah, [ViewLog]));
        using HttpClient viewsElsewhere = await HolderAsync(ahmed, "views-elsewhere", (Riyadh, [ViewLog]), (Jeddah, [view]));
        await CreateUserAsync(ahmed, "audits-everywhere", (await RoleOfLevelAsync(ahmed, "platform", ViewLog), null));
        using HttpClient auditsEverywhere = await SignInNewUserAsync("audits-everywhere");
        using HttpClient guardian = await GuardianBranchesTests.SignInGuardianAsync(Factory);
        foreach ((string who, HttpClient client, Guid[] worksIn) in new[]
        {
            ("the Branch Manager of Jeddah", managerOfJeddah, new[] { Jeddah }), ("only views the record", onlyViews, [Riyadh]),
            ("only reads the log", onlyAudits, [Riyadh]), ("reads the log in Jeddah", auditsElsewhere, [Riyadh, Jeddah]),
            ("views records in Jeddah", viewsElsewhere, [Riyadh, Jeddah]),
            ("only reads the log, in every branch", auditsEverywhere, [Riyadh]), ("a guardian", guardian, [Riyadh]),
        })
        {
            foreach (Guid? branch in (Guid?[])[null, .. worksIn])
            {
                client.WorkIn(branch);
                Assert.Equal((who, branch, hidden), (who, branch, await RefusalAsync(client, history(id))));
            }
        }

        // An id that no record has, also for who reads the whole log.
        Assert.Equal(hidden, await RefusalAsync(ahmed, history(Guid.CreateVersion7())));
        using HttpClient nobody = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await nobody.GetAsync(TestApi.Url(history(id)))).StatusCode);
    }

    /// <summary>The Head Supervisor holds both permissions in every branch. The data of an inactive branch is only for who manages the branches, and so is
    /// this history.</summary>
    /// <param name="id">A record that Ahmed made.</param>
    protected async Task AssertTheHeadSupervisorReadsItWhileTheBranchIsActiveAsync(HttpClient ahmed, string entity, string module, Func<Guid, string> history, Guid id)
    {
        await ChangeByAJobAsync(entity, module, id);
        using HttpClient layla = await StaffAsync(ahmed, "layla", "special_education_supervisor");
        Assert.Equal(["Update", "Create"], Actions(await ReadAsync(layla, history(id))));
        // Who appoints Supervisors finds all the staff among the users.
        Assert.Equal(["nobody", ApiFactory.Ahmed], await MadeByAsync(layla, history(id)));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/deactivate", null, HttpStatusCode.OK);

        Assert.Equal(await RefusalAsync(layla, history(Guid.CreateVersion7())), await RefusalAsync(layla, history(id)));
        Assert.Equal(["Update", "Create"], Actions(await ReadAsync(ahmed, history(id))));
    }

    /// <summary>Who made the change, as the reader gets it: the e-mail address, <c>nobody</c> for a job, or <c>hidden</c> for somebody whom the reader may not
    /// know. Then the row holds neither the address nor the id, which a new record has among its values too.</summary>
    protected async Task<string[]> MadeByAsync(HttpClient client, string history)
    {
        List<string> made = [];
        foreach (JsonElement row in Rows(await ReadAsync(client, history)))
        {
            string? email = row.GetProperty("userEmail").GetString();
            string? id = row.GetProperty("userId").GetString();
            bool isHidden = row.TryGetProperty("isActorHidden", out JsonElement hidden) && hidden.GetBoolean();
            Assert.Equal(email is null, id is null);
            if (isHidden)
            {
                Assert.Null(email);
                string[] actor = await Factory.ScalarAsync<string[]>("select array[user_id, user_email] from shared.audit_logs where id = @id",
                    ("id", row.GetProperty("id").GetGuid()));
                Assert.All(actor, a => Assert.DoesNotContain(a, row.GetRawText(), StringComparison.Ordinal));
            }

            made.Add(isHidden ? "hidden" : email ?? "nobody");
        }

        return [.. made];
    }

    /// <summary>Takes every role from the user.</summary>
    protected Task TakeRolesAsync(Guid user) => Factory.ExecuteAsync("delete from identity.user_role_assignments where \"UserId\" = @user", ("user", user));

    /// <summary>Takes the roles in this branch from the user.</summary>
    protected Task TakeRolesAsync(Guid user, Guid branch) => Factory.ExecuteAsync(
        "delete from identity.user_role_assignments where \"UserId\" = @user and \"ScopeId\" = @branch", ("user", user), ("branch", branch));

    /// <summary>What a job of the platform leaves in the log.</summary>
    protected Task ChangeByAJobAsync(string entity, string module, Guid id) => Factory.ExecuteAsync("""
        insert into shared.audit_logs (id, action, entity_name, entity_id, module, timestamp) values (gen_random_uuid(), 2, @entity, @id, @module, now())
        """, ("entity", entity), ("module", module), ("id", id.ToString()));

    /// <summary>A role of its own with exactly these permissions, to give in a branch.</summary>
    protected static Task<Guid> RoleAsync(HttpClient ahmed, params string[] permissions) => RoleOfLevelAsync(ahmed, "branch", permissions);

    /// <param name="level"><c>platform</c> for a role in the whole organization, or <c>branch</c>.</param>
    protected static async Task<Guid> RoleOfLevelAsync(HttpClient ahmed, string level, params string[] permissions)
    {
        string name = $"Role {Guid.NewGuid():N}";
        return (await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, "/api/v1/identity/roles",
            new { nameAr = name, nameEn = name, level, permissions }, HttpStatusCode.Created)).GetProperty("id").GetGuid();
    }

    /// <summary>Signs in a new user who holds exactly these permissions in each of the branches.</summary>
    protected async Task<HttpClient> HolderAsync(HttpClient ahmed, string name, params (Guid Branch, string[] Permissions)[] held)
    {
        List<(Guid, Guid?)> assignments = [];
        foreach ((Guid branch, string[] permissions) in held)
        {
            assignments.Add((await RoleAsync(ahmed, permissions), branch));
        }

        await CreateUserAsync(ahmed, name, [.. assignments]);
        return await SignInNewUserAsync(name);
    }

    /// <summary>The status and the whole answer of a request that is refused, but for the id of the request.</summary>
    protected static async Task<string> RefusalAsync(HttpClient client, string url)
    {
        HttpResponseMessage response = await client.GetAsync(TestApi.Url(url));
        string text = await response.Content.ReadAsStringAsync();
        Assert.False(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {text}");
        JsonObject problem = JsonNode.Parse(text)!.AsObject();
        Assert.True(problem.Remove("traceId"));
        return $"{(int)response.StatusCode} {problem.ToJsonString()}";
    }

    protected static Task<JsonElement> ReadAsync(HttpClient client, string url) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, url, null, HttpStatusCode.OK);

    protected static JsonElement[] Rows(JsonElement page) => [.. page.GetProperty("items").EnumerateArray()];

    protected static string[] Actions(JsonElement page) => [.. Rows(page).Select(r => r.GetProperty("action").GetString()!)];

    protected static (int Page, int PageSize, int Total) Paging(JsonElement page) =>
        (page.GetProperty("page").GetInt32(), page.GetProperty("pageSize").GetInt32(), page.GetProperty("totalCount").GetInt32());
}
