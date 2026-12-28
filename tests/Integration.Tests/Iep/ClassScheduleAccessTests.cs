using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 93: the Class Schedule is for the Supervisors of the branch and the Head Supervisor alone, and nobody else finds out about a
/// draft.</summary>
public sealed class ClassScheduleAccessTests(ApiFactory factory) : ClassScheduleTestBase(factory)
{
    [Fact]
    public async Task OnlyTheSupervisorsOfTheBranchAndTheHeadSupervisor_HaveIt()
    {
        using Planned p = await PlannedAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(p.World.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        using HttpClient admin = await AdminAsync();
        JsonElement item = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Wednesday));
        uint? version = VersionOf(await ScheduleAsync(p.Huda));

        // The care team member too, for the week in which their own sessions are.
        foreach (HttpClient other in new[] { p.Mohamed, sara, coordinator, guardian, p.World.Ahmed, admin })
        {
            foreach ((HttpMethod method, string part, object? body) in Requests(p, item))
            {
                using HttpResponseMessage answer = await SendVersionedAsync(other, method, ScheduleUrl(part), body, null);
                Assert.True(answer.StatusCode == HttpStatusCode.Forbidden, $"{method} {part}: {(int)answer.StatusCode}");
            }
        }

        // For the Supervisor of another branch there is no such branch.
        foreach ((HttpMethod method, string part, object? body) in Requests(p, item))
        {
            using HttpResponseMessage answer = await SendVersionedAsync(p.World.Omar, method, ScheduleUrl(part), body, null);
            Assert.True(answer.StatusCode == HttpStatusCode.NotFound, $"{method} {part}: {(int)answer.StatusCode}");
        }

        Assert.Equal((version, $"1@{Wednesday}*"), (VersionOf(await ScheduleAsync(p.Huda)), LineOf(await ScheduleAsync(p.Huda))));

        // The Head Supervisor does all of it in any branch.
        foreach ((HttpMethod method, string part, object? body) in Requests(p, item))
        {
            using HttpResponseMessage answer = await SendVersionedAsync(
                p.Layla, method, ScheduleUrl(part), body, part.StartsWith("/approve", StringComparison.Ordinal) ? VersionOf(await ScheduleAsync(p.Layla)) : null);
            Assert.True(answer.StatusCode == HttpStatusCode.OK, $"{method} {part}: {(int)answer.StatusCode} {await answer.Content.ReadAsStringAsync()}");
        }
    }

    [Fact]
    public async Task ADeactivatedBranch_IsNotThere_AlsoForTheHeadSupervisor()
    {
        using Planned p = await PlannedAsync();
        JsonElement item = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Wednesday));
        await SendAsync(p.World.Ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/deactivate", null, HttpStatusCode.OK);

        // Only who manages the branches still opens it.
        foreach ((HttpMethod method, string part, object? body) in Requests(p, item))
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, "common.not_found", SendVersionedAsync(p.Layla, method, ScheduleUrl(part), body, null));
        }
    }

    [Fact]
    public async Task NobodyElse_FindsAnythingOfADraft_InAnyAnswerTheyCanGet()
    {
        using Planned p = await PlannedAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(p.World.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        using HttpClient noor = await StaffAsync(p.World.Ahmed, "noor", Teacher, Riyadh);
        await ReadAsync(TryPutAsync(p.Huda, p.Iep, "guardian-view", new { guardianSees = GoalsAndServices.Append("SessionDetailsAndNotes") }));
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await PlanAsync(p.Huda, p.Iep, p.Speech, (4, Thursday));
        await DrainOutboxAsync();
        (string Who, HttpClient Client)[] readers =
            [("mohamed", p.Mohamed), ("sara", sara), ("coordinator", coordinator), ("guardian", guardian), ("noor", noor), ("ahmed", p.World.Ahmed)];
        string[] sessions = [.. (await SessionsOfAsync(p.Huda, p.Iep, p.Speech)).Select(s => SessionUrl(s))];
        string[] before = await AnswersAsync();

        // Everything that a draft can go through, but for the approval.
        JsonElement first = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Wednesday, blue, "High"));
        JsonElement second = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Wednesday));
        await ReadAsync(TryOrderAsync(p.Huda, p.MohamedId, Wednesday, SessionOf(second), SessionOf(first)));
        await ReadAsync(TryChangeAsync(p.Huda, second, Thursday, blue, "Low"));
        await PlaceAsync(p.Huda, p.Service, NextMonday);
        await ReadAsync(TryTakeOutAsync(p.Huda, ItemWith(await ScheduleAsync(p.Huda, NextMonday), 3)));
        await ReadAsync(TryCopyAsync(p.Huda, NextMonday));
        await DrainOutboxAsync();
        Assert.Equal($"1@{Wednesday}* 2@{Thursday}* 4@{Thursday}", LineOf(await ScheduleAsync(p.Huda)));

        Assert.Equal(before, await AnswersAsync());

        // Neither does an event that another module could hear.
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where type like '%ClassSchedule%'"));

        async Task<string[]> AnswersAsync()
        {
            string iep = IepUrl(Id(p.Iep));
            string child = $"/api/v1/iep/my-children/{p.World.Student}/ieps";
            string[] urls =
            [
                IepsOf(p.World.Student), iep, $"{iep}/history?pageSize=100", SessionsUrl(p.Iep), SessionsUrl(p.Iep, NextMonday), UndatedUrl(p.Iep, p.Speech),
                .. sessions, "/api/v1/iep/sessions/mine", NeedingAction, child, $"{child}/{Id(p.Iep)}/sessions",
                $"/api/v1/iep/my-children/{p.World.Student}/week", "/api/v1/iep/my-children/next-sessions", ClassUrl(p.World.Student), MyClasses, "/api/v1/notifications/me",
                "/api/v1/audit?pageSize=100", "/api/v1/audit?module=iep&pageSize=100", SchoolWorld.Rooms(Riyadh), ScheduleUrl(), ScheduleUrl("/changes"),
            ];
            List<string> answers = [];
            foreach ((string who, HttpClient client) in readers)
            {
                foreach (string url in urls)
                {
                    using HttpResponseMessage answer = await client.GetAsync(TestApi.Url(url));

                    // A refusal has a trace of its own each time.
                    string text = answer.IsSuccessStatusCode ? await answer.Content.ReadAsStringAsync() : await answer.CodeAsync() ?? string.Empty;
                    answers.Add($"{who} {url}: {(int)answer.StatusCode} {text}");
                }

                // What they are refused with does not tell either.
                foreach (string session in sessions)
                {
                    using HttpResponseMessage plan = await SendVersionedAsync(client, HttpMethod.Put, $"{session}/planned-date", new { plannedDate = Wednesday }, null);
                    using HttpResponseMessage substitute = await SendVersionedAsync(client, HttpMethod.Put, $"{session}/substitute", new { userId = (Guid?)null }, null);
                    answers.Add($"{who} {session}: {(int)plan.StatusCode} {await plan.CodeAsync()} {(int)substitute.StatusCode} {await substitute.CodeAsync()}");
                }
            }

            return [.. answers];
        }
    }

    /// <summary>Every route, with a request that a Supervisor can send in this order. To come to a group takes a second session: <see cref="ClassScheduleGroupTests"/>
    /// has it.</summary>
    private static (HttpMethod Method, string Part, object? Body)[] Requests(Planned p, JsonElement item) =>
    [
        (HttpMethod.Get, $"?week={Wednesday}", null),
        (HttpMethod.Get, $"/days?sessionId={SessionOf(item)}", null),
        (HttpMethod.Get, "/months/2030-01", null),
        (HttpMethod.Get, $"/places/{SessionOf(item)}/group", null),
        (HttpMethod.Get, "/changes", null),
        (HttpMethod.Put, $"/places/{SessionOf(item)}", new { day = Thursday, priority = "High" }),
        (HttpMethod.Put, "/order", new { teacherId = p.MohamedId, day = Thursday, sessionIds = new[] { SessionOf(item) } }),
        (HttpMethod.Delete, $"/places/{SessionOf(item)}/group", null),
        (HttpMethod.Delete, $"/places/{SessionOf(item)}", null),
        (HttpMethod.Post, "/places", new { sessionServiceId = p.Service, day = Wednesday }),
        (HttpMethod.Post, $"/approve?week={Wednesday}", null),
        (HttpMethod.Post, "/fill?week=2030-01-27", null),
        (HttpMethod.Get, $"/to-place?week={NextSunday}", null),
        (HttpMethod.Post, $"/copy?week={NextSunday}", null),
    ];
}
