using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;
using static Integration.Tests.Diagnosis.DiagnosisDefinitionTests;

namespace Integration.Tests.Diagnosis;

/// <summary>Diagnosis plan A6 (evaluations, E1–E6, E9) and A7 (parent area). Made-up data.</summary>
public sealed class EvaluationTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Evaluations = Dx + "/evaluations";
    private const string FatherPassword = "Father#2026-pass";

    private static async Task<JsonElement> SendAsync(HttpClient client, HttpMethod method, string url, object? body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using HttpRequestMessage request = new(method, TestApi.Url(url)) { Content = body is null ? null : JsonContent.Create(body) };
        HttpResponseMessage response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{method} {url}: {(int)response.StatusCode} {text}");
        return text.Length == 0 ? default : JsonElement.Parse(text);
    }

    private static JsonElement Section(JsonElement evaluation, string discipline) =>
        evaluation.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("discipline").GetString() == discipline);

    private static JsonElement Item(JsonElement evaluation, Guid skill) =>
        evaluation.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("skillId").GetGuid() == skill);

    private static object Answer(JsonElement item, int? level, string state = "Scored") =>
        new { itemId = Id(item), resultState = state, level = state == "Scored" ? level : null };

    /// <summary>Waits for the outbox to deliver an in-app notification with this template to the client's user.</summary>
    private async Task<JsonElement> NotifiedAsync(HttpClient client, string templateKey)
    {
        for (int i = 0; i < 20; i++)
        {
            await Factory.ProcessOutboxAsync();
            JsonElement mine = await (await client.GetAsync(TestApi.Url("/api/v1/notifications/me?pageSize=100"))).ReadAsync<JsonElement>();
            foreach (JsonElement n in mine.GetProperty("page").GetProperty("items").EnumerateArray())
            {
                if (n.GetProperty("templateKey").GetString() == templateKey)
                {
                    return n;
                }
            }

            await Task.Delay(100);
        }

        throw new InvalidOperationException($"No {templateKey} notification arrived.");
    }

    /// <summary>Student A with both diagnoses confirmed, Mohamed on the care team (psychology), Noura as subject teacher.</summary>
    private async Task<(DxWorld World, HttpClient Ahmed, HttpClient Mohamed, HttpClient Noura)> SetUpAsync()
    {
        HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        DxWorld w = await DxWorld.CreateAsync(ahmed, sara, Riyadh, Jeddah);
        await StudentDiagnosisTests.ConfirmedAsync(ahmed, w.StudentA, w.Asd);
        await StudentDiagnosisTests.ConfirmedAsync(ahmed, w.StudentA, w.Adhd);
        JsonElement candidates = await SendAsync(ahmed, HttpMethod.Get, $"{Dx}/students/{w.StudentA}/care-team/candidates?search=mohamed", null);
        await PostAsync(ahmed, $"students/{w.StudentA}/care-team", new { userId = candidates[0].GetProperty("userId").GetGuid(), discipline = "Psychology" });
        await PostAsync(ahmed, $"students/{w.StudentA}/care-team", new { userId = w.School.Noura, discipline = "SubjectTeacher" });
        HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        HttpClient noura = await w.School.NouraAsync(Factory, Riyadh);
        return (w, ahmed, mohamed, noura);
    }

    [Fact]
    public async Task Evaluation_FromStartToApproval()
    {
        (DxWorld w, HttpClient ahmed, HttpClient mohamed, HttpClient noura) = await SetUpAsync();
        using (ahmed)
        using (mohamed)
        using (noura)
        {
            // Periodic needs an approved evaluation before it.
            await SendAsync(ahmed, HttpMethod.Post, $"{Dx}/students/{w.StudentA}/evaluations", new { type = "Periodic" }, HttpStatusCode.BadRequest);
            JsonElement e = await SendAsync(ahmed, HttpMethod.Post, $"{Dx}/students/{w.StudentA}/evaluations", new { type = "Initial" }, HttpStatusCode.Created);
            await SendAsync(ahmed, HttpMethod.Post, $"{Dx}/students/{w.StudentA}/evaluations", new { type = "Initial" }, HttpStatusCode.Conflict);
            Guid id = Id(e);

            // Core + both diagnoses, the shared metric once (from both), sections per discipline, assignees from the care team.
            Assert.Equal(4, e.GetProperty("items").GetArrayLength());
            JsonElement shared = Item(e, w.Metrics.Skills[1]);
            Assert.Equal(2, shared.GetProperty("sourceDiagnosisIds").GetArrayLength());
            Assert.True(Item(e, w.Metrics.Skills[3]).GetProperty("isCore").GetBoolean());
            Assert.Equal(4, e.GetProperty("sections").GetArrayLength());
            Assert.Equal("Psychology", Section(e, "Psychology").GetProperty("discipline").GetString());
            Assert.Equal(w.School.Noura, Section(e, "SubjectTeacher").GetProperty("assigneeId").GetGuid());
            Assert.True(e.GetProperty("parentQuestionnaireOpen").GetBoolean());

            // A Catalog edit after the start does not change the item (names and revision frozen).
            HttpResponseMessage renamed = await ahmed.PutAsJsonAsync(TestApi.Url($"/api/v1/catalog/skills/{w.Metrics.Skills[1]}"), new
            {
                nameAr = "اسم جديد", nameEn = "Renamed skill", parentId = w.Metrics.HeadingId,
                attributes = new { observableBehavior = new { ar = "سلوك", en = "Behaviour" } },
            });
            Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
            JsonElement again = await SendAsync(mohamed, HttpMethod.Get, $"{Evaluations}/{id}", null);
            Assert.Equal("Skill 2", Item(again, w.Metrics.Skills[1]).GetProperty("nameEn").GetString());
            Assert.Equal(1, Item(again, w.Metrics.Skills[1]).GetProperty("skillRevision").GetInt32());

            // Mohamed fills and submits psychology; Noura may not fill his section; a submitted section is closed to him.
            Guid psychology = Id(Section(e, "Psychology"));
            await SendAsync(noura, HttpMethod.Put, $"{Evaluations}/{id}/sections/{psychology}", new { answers = new[] { Answer(shared, 1) } }, HttpStatusCode.Forbidden);
            await SendAsync(mohamed, HttpMethod.Post, $"{Evaluations}/{id}/sections/{psychology}/submit", null, HttpStatusCode.Conflict);
            await SendAsync(mohamed, HttpMethod.Put, $"{Evaluations}/{id}/sections/{psychology}", new { answers = new[] { Answer(shared, 7) } }, HttpStatusCode.BadRequest);
            await SendAsync(mohamed, HttpMethod.Put, $"{Evaluations}/{id}/sections/{psychology}", new { answers = new[] { Answer(shared, 1) } });
            JsonElement submitted = await SendAsync(mohamed, HttpMethod.Post, $"{Evaluations}/{id}/sections/{psychology}/submit", null);
            Assert.Equal("Skill 2", Section(submitted, "Psychology").GetProperty("weaknesses").GetString() is { } weak && weak.Contains("مهارة 2", StringComparison.Ordinal)
                ? "Skill 2" : "missing");
            await SendAsync(mohamed, HttpMethod.Put, $"{Evaluations}/{id}/sections/{psychology}", new { answers = new[] { Answer(shared, 3) } }, HttpStatusCode.Conflict);

            // My tasks: Noura has the subject teacher section.
            JsonElement tasks = await SendAsync(noura, HttpMethod.Get, $"{Evaluations}/my-tasks", null);
            Assert.Single(tasks.EnumerateArray());

            // The supervisor returns psychology; Mohamed changes and resubmits.
            await SendAsync(ahmed, HttpMethod.Post, $"{Evaluations}/{id}/sections/{psychology}/return", new { reason = "" }, HttpStatusCode.BadRequest);
            JsonElement returned = await SendAsync(ahmed, HttpMethod.Post, $"{Evaluations}/{id}/sections/{psychology}/return", new { reason = "Check the score" });
            Assert.Equal("Returned", Section(returned, "Psychology").GetProperty("status").GetString());
            JsonElement told = await NotifiedAsync(mohamed, "diagnosis.section_returned");
            Assert.Contains("Check the score", told.GetProperty("bodyEn").GetString(), StringComparison.Ordinal);
            Assert.Contains("psychology", told.GetProperty("bodyEn").GetString(), StringComparison.Ordinal);
            await SendAsync(mohamed, HttpMethod.Put, $"{Evaluations}/{id}/sections/{psychology}", new { answers = new[] { Answer(shared, 1) } });
            await SendAsync(mohamed, HttpMethod.Post, $"{Evaluations}/{id}/sections/{psychology}/submit", null);

            // The other sections: Noura (medium), the supervisor fills the unassigned ones.
            Guid subject = Id(Section(e, "SubjectTeacher"));
            await SendAsync(noura, HttpMethod.Put, $"{Evaluations}/{id}/sections/{subject}", new { answers = new[] { Answer(Item(e, w.Metrics.Skills[2]), 2) } });
            await SendAsync(noura, HttpMethod.Post, $"{Evaluations}/{id}/sections/{subject}/submit", null);
            Guid speech = Id(Section(e, "SpeechLanguage"));
            await SendAsync(ahmed, HttpMethod.Put, $"{Evaluations}/{id}/sections/{speech}", new { answers = new[] { Answer(Item(e, w.Metrics.Skills[0]), 3) } });
            await SendAsync(ahmed, HttpMethod.Post, $"{Evaluations}/{id}/sections/{speech}/submit", null);
            await SendAsync(ahmed, HttpMethod.Post, $"{Evaluations}/{id}/approve", new { parentVisibility = "Summary" }, HttpStatusCode.Conflict);
            Guid core = Id(Section(e, "SpecialEducation"));
            await SendAsync(ahmed, HttpMethod.Put, $"{Evaluations}/{id}/sections/{core}", new { answers = new[] { Answer(Item(e, w.Metrics.Skills[3]), null, "NotAssessed") } });
            JsonElement all = await SendAsync(ahmed, HttpMethod.Post, $"{Evaluations}/{id}/sections/{core}/submit", null);
            Assert.Equal("Submitted", all.GetProperty("status").GetString());

            // Weak points (E9): lowest level → Add to IEP, other levels below mastery → Monitor; good and not assessed are not weak.
            Assert.Equal("AddToIep", Item(all, w.Metrics.Skills[1]).GetProperty("decision").GetString());
            Assert.Equal("Monitor", Item(all, w.Metrics.Skills[2]).GetProperty("decision").GetString());
            Assert.False(Item(all, w.Metrics.Skills[0]).GetProperty("isWeak").GetBoolean());
            Assert.False(Item(all, w.Metrics.Skills[3]).GetProperty("isWeak").GetBoolean());

            // Only the approver decides; decisions are on weak points only.
            await SendAsync(mohamed, HttpMethod.Put, $"{Evaluations}/{id}/decisions", new { decisions = Array.Empty<object>() }, HttpStatusCode.NotFound);
            await SendAsync(ahmed, HttpMethod.Put, $"{Evaluations}/{id}/decisions",
                new { decisions = new[] { new { itemId = Id(Item(all, w.Metrics.Skills[0])), decision = "AddToIep" } } }, HttpStatusCode.BadRequest);
            await SendAsync(ahmed, HttpMethod.Put, $"{Evaluations}/{id}/decisions",
                new { decisions = new[] { new { itemId = Id(Item(all, w.Metrics.Skills[2])), decision = "NoAction", priority = (int?)null, note = "Fine for now" } }, summary = "Summary" });
            await SendAsync(ahmed, HttpMethod.Post, $"{Evaluations}/{id}/approve", new { parentVisibility = "Everything" }, HttpStatusCode.BadRequest);
            JsonElement approved = await SendAsync(ahmed, HttpMethod.Post, $"{Evaluations}/{id}/approve", new { parentVisibility = "SummaryAndPoints" });
            Assert.Equal("Approved", approved.GetProperty("status").GetString());

            // Approved is read-only.
            await SendAsync(ahmed, HttpMethod.Put, $"{Evaluations}/{id}/sections/{core}", new { answers = Array.Empty<object>() }, HttpStatusCode.Conflict);
            await SendAsync(ahmed, HttpMethod.Post, $"{Evaluations}/{id}/sections/{core}/return", new { reason = "x" }, HttpStatusCode.Conflict);

            // A periodic evaluation links the approved one; the comparison shows previous → now.
            JsonElement periodic = await SendAsync(ahmed, HttpMethod.Post, $"{Dx}/students/{w.StudentA}/evaluations", new { type = "Periodic" }, HttpStatusCode.Created);
            Assert.Equal(id, periodic.GetProperty("previousEvaluationId").GetGuid());
            Assert.Equal(1, Item(periodic, w.Metrics.Skills[1]).GetProperty("previousLevel").GetInt32());
            JsonElement comparison = await SendAsync(ahmed, HttpMethod.Get, $"{Evaluations}/{Id(periodic)}/comparison", null);
            Assert.Equal(4, comparison.GetProperty("rows").GetArrayLength());
            Assert.Equal(1, comparison.GetProperty("headings")[0].GetProperty("previousAtMastery").GetInt32());

            // A teacher of another group cannot open it.
            Assert.Equal(HttpStatusCode.NotFound, (await noura.GetAsync(TestApi.Url($"{Dx}/students/{w.StudentB}/evaluations"))).StatusCode);
        }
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

    [Fact]
    public async Task Parent_AnswersTheQuestionnaire_AndSeesOnlyWhatWasAllowed()
    {
        (DxWorld w, HttpClient ahmed, HttpClient mohamed, HttpClient noura) = await SetUpAsync();
        using (ahmed)
        using (mohamed)
        using (noura)
        {
            using HttpClient father = await FatherAsync("1700000001");
            JsonElement e = await SendAsync(ahmed, HttpMethod.Post, $"{Dx}/students/{w.StudentA}/evaluations", new { type = "Initial" }, HttpStatusCode.Created);
            string mine = $"{Dx}/my-children/{w.StudentA}";
            Assert.Equal($"/my-children/{w.StudentA}", (await NotifiedAsync(father, "diagnosis.parent_questionnaire")).GetProperty("link").GetString());

            JsonElement diagnoses = await SendAsync(father, HttpMethod.Get, $"{mine}/diagnoses", null);
            Assert.Equal(2, diagnoses.GetArrayLength());
            JsonElement questionnaires = await SendAsync(father, HttpMethod.Get, $"{mine}/questionnaires", null);
            JsonElement items = questionnaires[0].GetProperty("items");
            Assert.Single(items.EnumerateArray());
            Guid parentItem = items[0].GetProperty("itemId").GetGuid();
            await SendAsync(father, HttpMethod.Put, $"{mine}/questionnaires/{Id(e)}",
                new { answers = new[] { new { itemId = Id(Item(e, w.Metrics.Skills[1])), resultState = "Scored", level = 1 } } }, HttpStatusCode.NotFound);
            await SendAsync(father, HttpMethod.Put, $"{mine}/questionnaires/{Id(e)}", new { answers = new[] { new { itemId = parentItem, resultState = "Scored", level = 1 } } });

            // Staff see the parent's answer; it does not make a weak point.
            JsonElement seen = await SendAsync(ahmed, HttpMethod.Get, $"{Evaluations}/{Id(e)}", null);
            Assert.Equal(1, Item(seen, w.Metrics.Skills[0]).GetProperty("parent").GetProperty("level").GetInt32());

            // Another child is not his.
            Assert.Equal(HttpStatusCode.NotFound, (await father.GetAsync(TestApi.Url($"{Dx}/my-children/{w.StudentB}/diagnoses"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await noura.GetAsync(TestApi.Url($"{mine}/diagnoses"))).StatusCode);

            // Finish: everything good except the shared metric (weak). Visibility Summary hides the points.
            foreach ((string discipline, int skill, int level) in new[] { ("SpeechLanguage", 0, 3), ("Psychology", 1, 1), ("SubjectTeacher", 2, 3), ("SpecialEducation", 3, 3) })
            {
                Guid section = Id(Section(e, discipline));
                await SendAsync(ahmed, HttpMethod.Put, $"{Evaluations}/{Id(e)}/sections/{section}", new { answers = new[] { Answer(Item(e, w.Metrics.Skills[skill]), level) } });
                await SendAsync(ahmed, HttpMethod.Post, $"{Evaluations}/{Id(e)}/sections/{section}/submit", null);
            }

            await SendAsync(father, HttpMethod.Put, $"{mine}/questionnaires/{Id(e)}", new { answers = new[] { new { itemId = parentItem, resultState = "Scored", level = 2 } } },
                HttpStatusCode.Conflict);
            Assert.Empty((await SendAsync(father, HttpMethod.Get, $"{mine}/evaluations", null)).EnumerateArray());
            await SendAsync(ahmed, HttpMethod.Post, $"{Evaluations}/{Id(e)}/approve", new { parentVisibility = "Summary", summary = "Good progress" });
            JsonElement shared = await SendAsync(father, HttpMethod.Get, $"{mine}/evaluations", null);
            Assert.Equal("Good progress", shared[0].GetProperty("summary").GetString());
            Assert.Empty(shared[0].GetProperty("points").EnumerateArray());
        }
    }
}
