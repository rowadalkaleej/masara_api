using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Integration.Tests.Diagnosis;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 83: an IEP that ended is read only, for every role. Every route that changes an IEP is tried, as the host has
/// them: a new one fails here until it has a request below, and then until its handler refuses an ended IEP.</summary>
[Trait("Category", "Lists")]
public sealed partial class EndedIepTests(ApiFactory factory) : IepSectionTestBase(factory)
{
    /// <summary>Of the routes under one IEP, and under one of its sessions.</summary>
    private static readonly string[] Prefixes = ["/api/v1/iep/ieps/{id:guid}/", "/api/v1/iep/sessions/{sessionId:guid}/"];

    /// <summary>What a care team member does on an open IEP, on the objective they are responsible for and the session they give among others. They
    /// are refused by the end of the IEP, and for everything else because they are no Supervisor.</summary>
    private static readonly HashSet<string> ForTheCareTeam =
    [
        "Iep.AddIepObjective", "Iep.ChangeIepObjective", "Iep.RemoveIepObjective", "Iep.WritePendingObjective", "Iep.RewordPendingObjective",
        "Iep.AnswerReviewFlag", "Iep.DismissReviewFlag",
        "Iep.SuggestSupportService", "Iep.SuggestIepAccommodation", "Iep.AddConsultation", "Iep.CorrectConsultation", ViewOfAReview,
        "Iep.StartSession", "Iep.UndoSessionStart", "Iep.RecordSession", "Iep.SignSession", "Iep.CompleteSession", "Iep.MarkSessionNotHeld", "Iep.SetSessionBack",
        "Iep.ChangeSession", "Iep.AddSessionFile", "Iep.RemoveSessionFile",
    ];

    /// <summary>What a Supervisor does with an ended IEP too: changing what the guardians see of it, which <see cref="GuardianIepTests"/> and
    /// <see cref="GuardianSessionTests"/> have, and of a file, which <see cref="GuardianSessionFileTests"/> has, reopening it, which <see cref="IepReopenTests"/>
    /// has, and making a progress report of a Completed one, which is no edit of the IEP and which <see cref="ProgressReportTests"/> has.</summary>
    private static readonly HashSet<string> AllowedAfterTheEnd =
    [
        "Iep.ChangeGuardianView", "Iep.ShowCancelledIep", "Iep.ReopenIep", "Iep.SetSessionGuardianView", "Iep.SetSessionFileGuardianView",
        "Iep.CreateProgressReport",
    ];

    /// <summary>The one thing that only the care team does: a Supervisor who is not on it is refused, whatever the status.</summary>
    private const string ViewOfAReview = "Iep.WriteReviewView";

    [Theory]
    [InlineData("Completed")]
    [InlineData("Cancelled")]
    public async Task EveryRouteThatChangesAnIep_IsRefusedOnAnEndedOne_ForEveryRole(string status)
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        Guid session = Id((await ItemsAsync(w.Mohamed, $"{IepUrl(Id(iep))}/{UrlOf(Assert.Single(SessionServices(iep)), "/sessions/undated")}"))[0]);
        await ReadAsync(status == "Completed" ? TryCompleteAsync(w.Huda, iep) : TryCancelIepAsync(w.Huda, iep));
        string before = (await OnlyIepAsync(w.Huda, w.Student)).GetRawText();
        int lines = (await HistoryAsync(w.Huda, iep)).Length;
        Dictionary<string, Func<HttpContent?>> requests = Requests(w, iep, await DomainAsync(w));
        RouteEndpoint[] routes = [.. Routes()];
        Assert.Equal(requests.Keys.Order(StringComparer.Ordinal), routes.Select(NameOf).Order(StringComparer.Ordinal));

        List<string> problems = [];
        foreach (RouteEndpoint route in routes)
        {
            string name = NameOf(route);
            (HttpStatusCode, string) byEnd = (HttpStatusCode.Conflict, NotOpenIep);
            (HttpStatusCode, string) byRole = (HttpStatusCode.Forbidden, IepSupervisorOnly);
            (HttpStatusCode, string) forSupervisors = name == ViewOfAReview ? (HttpStatusCode.Forbidden, "iep.reviews.care_team_only") : byEnd;
            await TryAsync("huda", w.Huda, forSupervisors);
            await TryAsync("layla", w.Layla, forSupervisors);
            await TryAsync("mohamed", w.Mohamed, ForTheCareTeam.Contains(name) ? byEnd : byRole);
            await TryAsync("sara", sara, null);

            async Task TryAsync(string who, HttpClient client, (HttpStatusCode Status, string Code)? expected)
            {
                using HttpRequestMessage request = new(new HttpMethod(MethodOf(route)), TestApi.Url(UrlOf(route, iep, session))) { Content = requests[name]() };
                using HttpResponseMessage answer = await client.SendAsync(request);
                string text = await answer.Content.ReadAsStringAsync();

                // A Branch Manager only reads, whatever the status.
                bool isRight = expected is { } e
                    ? answer.StatusCode == e.Status && Text(JsonElement.Parse(text), "code") == e.Code
                    : answer.StatusCode == HttpStatusCode.Forbidden;
                if (!isRight)
                {
                    problems.Add($"{name} for {who}: {(int)answer.StatusCode} {text}");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        Assert.Equal(before, (await OnlyIepAsync(w.Huda, w.Student)).GetRawText());
        Assert.Equal(lines, (await HistoryAsync(w.Huda, iep)).Length);
    }

    [Fact]
    public async Task AnEndedIep_IsStillRead_AndItsFilesAreOpenedAndLogged()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        using (HttpRequestMessage attach = new(HttpMethod.Put, TestApi.Url($"{IepUrl(Id(iep))}/class-timetable")) { Content = File() })
        {
            iep = await ReadAsync(w.Huda.SendAsync(attach));
        }

        string timetable = $"{IepUrl(Id(iep))}/class-timetables/{Id(iep.GetProperty("classTimetable"))}";
        await ReadAsync(TryCompleteAsync(w.Huda, iep));

        foreach (HttpClient reader in new[] { w.Huda, w.Mohamed, sara })
        {
            Assert.Equal("Completed", Text(await OnlyIepAsync(reader, w.Student), "status"));
            Assert.NotEmpty(await HistoryAsync(reader, iep));
            using HttpResponseMessage opened = await reader.GetAsync(TestApi.Url($"{timetable}/file"));
            Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        }

        Assert.Equal(3, (await ListAsync(w.Huda, $"{timetable}/openings")).Length);
    }

    /// <summary>A request for each route that its validator lets through. An id of a part is one that the IEP does not have, but for the
    /// objective, whose person decides who may change it.</summary>
    private Dictionary<string, Func<HttpContent?>> Requests(SectionWorld w, JsonElement iep, Guid domain)
    {
        var other = Guid.CreateVersion7();
        object level = new { strengths = new { ar = "أ" }, needs = new { }, domainId = domain };
        object behaviour = new
        {
            behaviour = "يصرخ", likelyReason = "Attention", strategyIds = new[] { other }, responsibleId = w.MohamedId, replacementBehaviour = "يرفع يده", whatToDo = "نمدح",
        };
        object action = new { description = "زيارة", responsibleId = w.MohamedId, dueDate = InDays(5) };
        object consultation = new { heldOn = InDays(0), participants = "محمد", topic = "النطق" };
        object objective = new
        {
            objective = new
            {
                measurementType = "Rating", target = 8, masteryRule = new { sessions = 2, consecutive = true }, priority = 1, pointIds = Array.Empty<Guid>(),
            },
        };
        object instruction = new { objectiveId = other, instruction = new { en = "Count the stairs" } };
        object review = new { reviewedOn = InDays(0), recommendations = "نعم", decisions = new[] { new { goalId = other, decision = "Continue" } } };
        object reason = new { reason = "سبب" };
        object text = new { text = "نص" };
        object note = new { note = "نص" };
        object record = new { record = new { results = Array.Empty<object>() } };
        Dictionary<string, object?> bodies = new()
        {
            ["Iep.ChooseIepAgeRange"] = new { ageRangeId = other },
            ["Iep.SwitchIepTemplate"] = new { templateId = other },
            ["Iep.StartIep"] = null,
            ["Iep.ChangeIepSettings"] = SettingsWith(iep, s => s["noticeDays"] = 5),
            ["Iep.AddPresentLevel"] = level,
            ["Iep.ChangePresentLevel"] = level,
            ["Iep.ChangeFamilyPriorities"] = text,
            ["Iep.ChangeStudentViews"] = text,
            ["Iep.AddIepObjective"] = new { objectiveId = other, pointIds = Array.Empty<Guid>() },
            ["Iep.ChangeIepObjective"] = objective,
            ["Iep.ChangeResponsible"] = new { userId = w.MohamedId },
            ["Iep.CorrectBaseline"] = new { baseline = 5, baselineOn = InDays(0), reason = "أعيد القياس." },
            ["Iep.StopIepObjective"] = reason,
            ["Iep.MasterIepObjective"] = reason,
            ["Iep.ReopenIepObjective"] = null,
            ["Iep.AnswerReviewFlag"] = note,
            ["Iep.DismissReviewFlag"] = note,
            ["Iep.RemoveIepObjective"] = null,
            ["Iep.WritePendingObjective"] = new { wording = Words(), pointIds = Array.Empty<Guid>(), domainId = domain },
            ["Iep.RewordPendingObjective"] = new { wording = Words() },
            ["Iep.ApprovePendingObjective"] = null,
            ["Iep.RejectPendingObjective"] = reason,
            ["Iep.AddSessionService"] = Session(other, w.MohamedId),
            ["Iep.ChangeSessionService"] = Session(other, null, "Individual", 2, 45),
            ["Iep.SetTotalSessions"] = new { totalSessions = 5 },
            ["Iep.ChangeServiceProvider"] = new { providerId = w.MohamedId },
            ["Iep.EndSessionService"] = new { endDate = InDays(5) },
            ["Iep.RemoveSessionService"] = null,
            ["Iep.AddExtraSession"] = null,
            ["Iep.AddSupportService"] = Support(other, w.MohamedId),
            ["Iep.ChangeSupportService"] = Support(other, w.MohamedId),
            ["Iep.EndSupportService"] = new { endDate = InDays(5) },
            ["Iep.RemoveSupportService"] = null,
            ["Iep.SuggestSupportService"] = Support(other, w.MohamedId),
            ["Iep.ApproveSuggestion"] = null,
            ["Iep.RejectSuggestion"] = reason,
            ["Iep.ChangeStaffMedicalNote"] = text,
            ["Iep.ChangeMedications"] = text,
            ["Iep.AddIepAccommodation"] = new { accommodationId = other, forAllSubjects = true },
            ["Iep.ChangeIepAccommodation"] = new { forAllSubjects = true },
            ["Iep.RemoveIepAccommodation"] = null,
            ["Iep.SuggestIepAccommodation"] = new { accommodationId = other, forAllSubjects = true },
            ["Iep.ChooseIepPlacement"] = new { kind = "ResourceRoom" },
            ["Iep.AddIepSessionForm"] = new { sessionFormId = other },
            ["Iep.RemoveIepSessionForm"] = null,
            ["Iep.AddIepSection"] = new { section = "FamilyRole" },
            ["Iep.RemoveIepSection"] = null,
            ["Iep.AddIepBehaviour"] = behaviour,
            ["Iep.ChangeIepBehaviour"] = behaviour,
            ["Iep.RemoveIepBehaviour"] = null,
            ["Iep.ChangeTransitionPlan"] = new { type = "Work", expectedDate = InDays(50) },
            ["Iep.RemoveTransitionPlan"] = null,
            ["Iep.AddTransitionAction"] = action,
            ["Iep.ChangeTransitionAction"] = action,
            ["Iep.TickTransitionAction"] = new { isDone = true },
            ["Iep.RemoveTransitionAction"] = null,
            ["Iep.ChangeFamilyRole"] = new { guidance = "القراءة" },
            ["Iep.AddFamilyPractice"] = instruction,
            ["Iep.ChangeFamilyPractice"] = instruction,
            ["Iep.RemoveFamilyPractice"] = null,
            ["Iep.AddConsultation"] = consultation,
            ["Iep.CorrectConsultation"] = consultation,
            ["Iep.RemoveConsultation"] = null,
            ["Iep.ActivateIep"] = new { endDate = InDays(50), guardianSees = GoalsAndServices },
            ["Iep.RecordTeamMeeting"] = new { heldOn = InDays(0), attendees = "محمد" },
            ["Iep.RecordIepReview"] = review,
            ["Iep.CorrectIepReview"] = review,
            ["Iep.RemoveIepReview"] = null,
            [ViewOfAReview] = text,
            ["Iep.ChangeIepEndDate"] = new { endDate = InDays(300) },
            ["Iep.CompleteIep"] = null,
            ["Iep.CancelIep"] = reason,
            ["Iep.PrepareNextIep"] = null,
            ["Iep.CarryObjectivesOver"] = new { objectiveIds = new[] { other } },
            ["Iep.DeleteDraftIep"] = reason,
            ["Iep.SetPlannedDate"] = new { plannedDate = InDays(1) },
            ["Iep.StartSession"] = null,
            ["Iep.UndoSessionStart"] = null,
            ["Iep.RecordSession"] = record,
            ["Iep.SignSession"] = record,
            ["Iep.CompleteSession"] = record,
            ["Iep.MarkSessionNotHeld"] = new { reason = "StudentAbsent" },
            ["Iep.SetSessionBack"] = null,
            ["Iep.SetSubstitute"] = new { userId = (Guid?)null },
            ["Iep.ChangeSession"] = new { record = new { results = Array.Empty<object>() }, reason = "سبب" },
            ["Iep.AcceptSessionChange"] = null,
            ["Iep.RejectSessionChange"] = reason,
            ["Iep.RemoveSessionFile"] = reason,
            ["Iep.AcceptSessionFileRemoval"] = null,
            ["Iep.RejectSessionFileRemoval"] = reason,
            ["Iep.RequireSessionFile"] = new { fileKind = "Photo" },
            ["Iep.StopRequiringSessionFile"] = null,
        };
        var requests = bodies.ToDictionary(
            b => b.Key, b => (Func<HttpContent?>)(() => b.Value is null ? null : JsonContent.Create(b.Value)));
        requests["Iep.AttachClassTimetable"] = File;
        requests["Iep.AttachMeetingCopy"] = File;
        requests["Iep.AttachReviewFile"] = File;
        requests["Iep.AddSessionFile"] = () => new MultipartFormDataContent
        {
            { new StringContent("ReportFile"), "kind" }, { new ByteArrayContent(Pdf), "file", "file.pdf" },
        };
        return requests;
    }

    private static MultipartFormDataContent File() => new() { { new ByteArrayContent(Pdf), "file", "file.pdf" } };

    /// <summary>Those of the <see cref="Prefixes"/> that are no GET, without <see cref="AllowedAfterTheEnd"/>.</summary>
    private IEnumerable<RouteEndpoint> Routes() => Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
        .Where(r => Array.Exists(Prefixes, p => r.RoutePattern.RawText!.StartsWith(p, StringComparison.Ordinal)) && MethodOf(r) != HttpMethod.Get.Method
            && !AllowedAfterTheEnd.Contains(NameOf(r)));

    private static string MethodOf(RouteEndpoint route) => Assert.Single(route.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods);

    private static string NameOf(RouteEndpoint route) => route.Metadata.GetRequiredMetadata<IEndpointNameMetadata>().EndpointName;

    private static string UrlOf(RouteEndpoint route, JsonElement iep, Guid session) => Parameter().Replace(route.RoutePattern.RawText!, p => p.Groups[1].Value switch
    {
        "id" => Id(iep).ToString(),
        "sessionId" => session.ToString(),
        "objectiveId" => Id(Own(iep, "Counts to ten")).ToString(),
        "section" => "FamilyRole",
        _ => Guid.CreateVersion7().ToString(),
    }).TrimEnd('/');

    [GeneratedRegex(@"\{(\w+)(?::\w+)?\}")]
    private static partial Regex Parameter();
}
