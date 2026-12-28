using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Education.Contracts.Teaching;
using Integration.Tests.Diagnosis;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 86: what a teacher of the student's group sees of the IEP, who that is, what they are told, and the line on
/// their home page.</summary>
public sealed partial class ClassAccommodationTests(ApiFactory factory) : ClassTestBase(factory)
{
    [Fact]
    public async Task TheTeacherOfTheGroup_SeesTheAccommodationsOfTheActiveIep_AndNeverThatThereIsAnotherOne()
    {
        using SectionWorld w = await SectionWorldAsync();
        using ClassWorld c = await ClassWorldAsync(w);
        (Guid time, Guid reader, Guid waiting) = (await AccommodationAsync(w, "TIME"), await AccommodationAsync(w, "READER", "Homework"), await AccommodationAsync(w, "WAITING"));
        JsonElement without = await GetAsync(c.Noura, ClassUrl(w.Student));
        Assert.Equal((0, true), (InClass(without).Length, IsNull(without, "lastNewsAt")));
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations",
            new { accommodationId = time, forAllSubjects = false, subjectIds = new[] { c.School.Science, c.School.Math }, note = "10 دقائق" }));
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(reader)));
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/accommodations", ForAll(waiting)));

        // A Draft looks like no IEP at all.
        Assert.Equal(without.GetRawText(), (await GetAsync(c.Noura, ClassUrl(w.Student))).GetRawText());
        Assert.Empty(await ListAsync(c.Noura, MyClasses));

        await ActivateAsync(w, iep);
        JsonElement view = await GetAsync(c.Noura, ClassUrl(w.Student));
        Assert.Equal(["student", "accommodations", "lastNewsAt"], view.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["id", "fullNameAr", "fullNameEn"], view.GetProperty("student").EnumerateObject().Select(p => p.Name));
        Assert.Equal(w.Student, Id(view.GetProperty("student")));
        Assert.Equal(["Homework", "Tests"], InClass(view).Select(a => Text(a, "type")));
        Assert.Equal(["accommodation", "type", "forAllSubjects", "subjects", "note", "mark"], InClass(view)[0].EnumerateObject().Select(p => p.Name));
        Assert.True(Is(InClass(view)[0], "forAllSubjects") && IsNull(InClass(view)[0], "note"));
        JsonElement chosen = InClass(view)[1];
        Assert.Equal((false, "10 دقائق", "Entry TIME"), (Is(chosen, "forAllSubjects"), Text(chosen, "note"), Text(chosen.GetProperty("accommodation"), "nameEn")));
        Assert.Equal(["Mathematics", "Science"], chosen.GetProperty("subjects").EnumerateArray().Select(s => Text(s, "nameEn")));
        Assert.Equal(view.GetRawText(), Assert.Single(await ListAsync(c.Noura, MyClasses)).GetRawText());

        // What changes, she sees at once.
        await ReadAsync(TryDeleteAsync(w.Huda, iep, $"accommodations/{Id(Accommodations(await OnlyIepAsync(w.Huda, w.Student))[0])}"));
        Assert.Equal("TIME:New", Marked(await GetAsync(c.Noura, ClassUrl(w.Student))));

        foreach (string status in new[] { "Completed", "Cancelled" })
        {
            await SetStatusAsync(Id(iep), status);
            Assert.Equal(without.GetRawText(), (await GetAsync(c.Noura, ClassUrl(w.Student))).GetRawText());
            Assert.Empty(await ListAsync(c.Noura, MyClasses));
        }
    }

    [Fact]
    public async Task EveryRouteOfTheIep_IsNotThere_ForATeacherOfTheGroup()
    {
        using SectionWorld w = await SectionWorldAsync();
        using ClassWorld c = await ClassWorldAsync(w);
        Guid time = await AccommodationAsync(w, "TIME");
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(time)));
        await ActivateAsync(w, iep);
        string before = (await OnlyIepAsync(w.Huda, w.Student)).GetRawText();
        RouteEndpoint[] routes =
        [
            .. Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Where(r => r.RoutePattern.RawText is { } url && (url.Contains("/iep/ieps/{", StringComparison.Ordinal)
                    || url.EndsWith("/iep/students/{studentId:guid}/ieps", StringComparison.Ordinal))),
        ];
        Assert.True(routes.Length > 50, $"Only {routes.Length} routes were found.");

        List<string> problems = [];
        foreach (RouteEndpoint route in routes)
        {
            HttpResponseMessage answer = await CallAsync(c.Noura, route, w.Student, iep);
            string text = await answer.Content.ReadAsStringAsync();
            if (answer.StatusCode != HttpStatusCode.NotFound
                || !text.Contains(IepNotFound, StringComparison.Ordinal) && !text.Contains(StudentIepsNotFound, StringComparison.Ordinal))
            {
                problems.Add($"{NameOf(route)}: {(int)answer.StatusCode} {text}");
            }
        }

        Assert.True(problems.Count == 0, $"A 400 means that EveryField lacks a field of the route.{Environment.NewLine}{string.Join(Environment.NewLine, problems)}");
        Assert.Equal(before, (await OnlyIepAsync(w.Huda, w.Student)).GetRawText());
        Assert.Equal("TIME:New", Marked(await GetAsync(c.Noura, ClassUrl(w.Student))));
    }

    [Fact]
    public async Task WhoTeachesTheGroup_IsAskedNow_AndNobodyElseSeesAnything()
    {
        using SectionWorld w = await SectionWorldAsync();
        using ClassWorld c = await ClassWorldAsync(w);
        (HttpClient ofB, Guid ofBId) = await TeacherAsync(w, c.School, "rami", Riyadh);
        (HttpClient ofGrade, Guid ofGradeId) = await TeacherAsync(w, c.School, "hind", Riyadh);
        (HttpClient ofJeddah, Guid ofJeddahId) = await TeacherAsync(w, c.School, "lama", Jeddah);
        (HttpClient free, _) = await TeacherAsync(w, c.School, "free", Riyadh);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await TeachAsync(w, c.School, Riyadh, ofBId, new { kind = "ClassTeacher", groupId = c.School.GroupB });
        await TeachAsync(w, c.School, Riyadh, ofGradeId, new { kind = "Subject", gradeSubjectId = c.School.G1Science });
        await TeachAsync(w, c.School, Jeddah, ofJeddahId, new { kind = "ClassTeacher", groupId = c.School.GroupJ });
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(await AccommodationAsync(w, "TIME"))));
        await ActivateAsync(w, iep);
        await DrainOutboxAsync();

        // The one of the whole grade teaches every group of it. A Supervisor has the IEP itself.
        await AssertSeeAsync(c.Noura, ofGrade);
        await AssertNothingAsync(ofB, ofJeddah, free, guardian, w.Huda, w.Omar, w.Ahmed, w.Mohamed);

        // To another group: nobody does anything on the IEP, and nobody is told.
        await MoveToGroupAsync(w, c, c.School.GroupB);
        await DrainOutboxAsync();
        await AssertSeeAsync(ofB, ofGrade);
        await AssertNothingAsync(c.Noura, ofJeddah);
        Assert.Empty(await ToldAsync(ofB, ClassKey));

        await TransferToJeddahAsync(w, c);
        await AssertSeeAsync(ofJeddah);
        await AssertNothingAsync(c.Noura, ofB, ofGrade);

        // A student who left has no teachers any more, also when the IEP is still Active.
        await WithdrawAsync(w.Ahmed, w.Student);
        await AssertNothingAsync(ofJeddah);

        async Task AssertSeeAsync(params HttpClient[] teachers)
        {
            foreach (HttpClient teacher in teachers)
            {
                Assert.Equal("TIME:New", Marked(await GetAsync(teacher, ClassUrl(w.Student))));
                Assert.Single(await ListAsync(teacher, MyClasses));
            }
        }

        async Task AssertNothingAsync(params HttpClient[] others)
        {
            foreach (HttpClient other in others)
            {
                await AssertNoViewAsync(other, w.Student);
            }
        }
    }

    [Fact]
    public async Task AnAssignmentThatEndsWithATerm_GivesTheViewOnlyUntilThen()
    {
        using SectionWorld w = await SectionWorldAsync();
        using ClassWorld c = await ClassWorldAsync(w);
        (HttpClient hind, Guid hindId) = await TeacherAsync(w, c.School, "hind", Riyadh);
        await TeachAsync(w, c.School, Riyadh, hindId, new { kind = "Subject", gradeSubjectId = c.School.G1Science, groupId = c.School.GroupA, endTermId = c.School.T3 });
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(await AccommodationAsync(w, "TIME"))));
        await ActivateAsync(w, iep);
        Assert.Single(await ListAsync(hind, MyClasses));

        // The third term starts in 70 days.
        MoveTo(75, 10);
        using HttpClient hindLater = await Factory.SignInAsync("hind@masara.test", NewPassword, Riyadh);
        using HttpClient nouraLater = await Factory.SignInAsync("noura@demo.masara.local", NewPassword, Riyadh);

        await AssertNoViewAsync(hindLater, w.Student);
        Assert.Single(await ListAsync(nouraLater, MyClasses));
    }

    /// <param name="zone">Of the branch; null for the default, which is that of Riyadh.</param>
    /// <param name="hour">In Riyadh, on the first day of the third term. The assignment ends with that term.</param>
    [Theory]
    [InlineData(null, 1, false)]
    [InlineData("America/New_York", 5, true)]
    public async Task ATermBegins_OnTheClockOfTheBranch(string? zone, int hour, bool teaches)
    {
        using SectionWorld w = await SectionWorldAsync();
        using ClassWorld c = await ClassWorldAsync(w);
        (_, Guid hindId) = await TeacherAsync(w, c.School, "hind", Riyadh);
        await TeachAsync(w, c.School, Riyadh, hindId, new { kind = "Subject", gradeSubjectId = c.School.G1Science, groupId = c.School.GroupA, endTermId = c.School.T3 });
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(await AccommodationAsync(w, "TIME"))));
        await ActivateAsync(w, iep);
        if (zone is not null)
        {
            await SetZoneAsync(w, Riyadh, zone);
        }

        MoveToDate(await FirstDayAsync(c.School.T3), hour);
        using HttpClient hind = await Factory.SignInAsync("hind@masara.test", NewPassword, Riyadh);

        Assert.Equal(teaches ? 1 : 0, (await ListAsync(hind, MyClasses)).Length);
    }

    [Fact]
    public async Task TheTeachersOfGroupsOfTwoBranches_GoByTheDayOfEach()
    {
        using SectionWorld w = await SectionWorldAsync();
        using ClassWorld c = await ClassWorldAsync(w);
        (_, Guid hindId) = await TeacherAsync(w, c.School, "hind", Riyadh);
        (_, Guid lamaId) = await TeacherAsync(w, c.School, "lama", Jeddah);
        await TeachAsync(w, c.School, Riyadh, hindId, new { kind = "Subject", gradeSubjectId = c.School.G1Science, groupId = c.School.GroupA, endTermId = c.School.T3 });
        await TeachAsync(w, c.School, Jeddah, lamaId, new { kind = "Subject", gradeSubjectId = c.School.G1Science, groupId = c.School.GroupJ, endTermId = c.School.T3 });
        await SetZoneAsync(w, Jeddah, "America/New_York");

        MoveToDate(await FirstDayAsync(c.School.T3), 5);

        (TaughtGroup inRiyadh, TaughtGroup inJeddah) = (new(c.School.GroupA, c.School.G1), new(c.School.GroupJ, c.School.G1));
        await using AsyncServiceScope services = Factory.Services.CreateAsyncScope();
        IReadOnlyList<GroupTeacher> teachers =
            await services.ServiceProvider.GetRequiredService<ITeacherDirectory>().GetTeachersOfGroupsAsync([inRiyadh, inJeddah]);
        Assert.Equal([new GroupTeacher(inRiyadh, c.School.Noura), new GroupTeacher(inJeddah, lamaId)], teachers);
    }

    [Fact]
    public async Task TheTeachersAreTold_OfTheActiveIepOnly_AndTheCareTeamNotTwice()
    {
        using SectionWorld w = await SectionWorldAsync();
        using ClassWorld c = await ClassWorldAsync(w);
        (Guid time, Guid reader) = (await AccommodationAsync(w, "TIME"), await AccommodationAsync(w, "READER", "Homework"));
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(time)));
        await DrainOutboxAsync();
        await AssertToldAsync(0);

        // The change on the Draft is delivered only after the activation, and is no news of its own.
        await ReadAsync(TryPutAsync(w.Huda, iep, $"accommodations/{Id(Accommodations(await OnlyIepAsync(w.Huda, w.Student))[0])}", new { forAllSubjects = true, note = "قبل" }));
        iep = await ActivateAsync(w, iep);
        await DrainOutboxAsync();
        await AssertToldAsync(1);
        JsonElement told = Assert.Single(await ToldAsync(c.Noura, ClassKey));
        Assert.Equal($"/iep/students/{w.Student}/accommodations", Text(told, "link"));
        Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
        Assert.DoesNotContain("TIME", told.GetRawText(), StringComparison.Ordinal);

        // Added, changed and removed. Another edit, and a save that changes nothing, are none of it.
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(reader)));
        string url = $"accommodations/{Id(Accommodations(await OnlyIepAsync(w.Huda, w.Student))[0])}";
        await ReadAsync(TryPutAsync(w.Huda, iep, url, new { forAllSubjects = true, note = "بصوت عال" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, url, new { forAllSubjects = true, note = "بصوت عال" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-priorities", new { text = "النوم" }));
        await ReadAsync(TryDeleteAsync(w.Huda, iep, url));
        await DrainOutboxAsync();
        await AssertToldAsync(4);
        foreach (HttpClient other in new[] { w.Mohamed, w.Huda, w.Omar })
        {
            Assert.Empty(await ToldAsync(other, ClassKey));
        }

        // On the care team she is told as they are.
        await AddMemberAsync(w.Huda, w.Student, c.School.Noura);
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(reader)));
        await DrainOutboxAsync();
        await AssertToldAsync(4);
        Assert.Single(await ToldAsync(c.Noura, ServiceEditedKey));

        async Task AssertToldAsync(int times) => Assert.Equal(times, (await ToldAsync(c.Noura, ClassKey)).Length);
    }

    [Fact]
    public async Task AnActivationWithoutAccommodations_IsNoNewsForTheTeachers()
    {
        using SectionWorld w = await SectionWorldAsync();
        using ClassWorld c = await ClassWorldAsync(w);
        await ActivateAsync(w, await DraftAsync(w));
        await DrainOutboxAsync();

        Assert.Empty(await ToldAsync(c.Noura, ClassKey));
        Assert.Empty(InClass(await GetAsync(c.Noura, ClassUrl(w.Student))));
        Assert.Empty(await ListAsync(c.Noura, MyClasses));
    }

    [Fact]
    public async Task TheHomePage_MarksWhatIsNewOrChanged_SinceTheTeacherLastLooked()
    {
        using SectionWorld w = await SectionWorldAsync();
        using ClassWorld c = await ClassWorldAsync(w);
        (HttpClient hind, Guid hindId) = await TeacherAsync(w, c.School, "hind", Riyadh);
        await TeachAsync(w, c.School, Riyadh, hindId, new { kind = "Subject", gradeSubjectId = c.School.G1Science });
        (Guid time, Guid reader, Guid seat) = (await AccommodationAsync(w, "TIME"), await AccommodationAsync(w, "READER"), await AccommodationAsync(w, "SEAT"));
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(time)));
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(reader)));
        await ActivateAsync(w, iep);
        JsonElement first = Assert.Single(await ListAsync(c.Noura, MyClasses));
        Assert.Equal("READER:New TIME:New", Marked(first));

        // Reading the list alone does not count as looking.
        Assert.Equal("READER:New TIME:New", Marked(Assert.Single(await ListAsync(c.Noura, MyClasses))));
        await LookAsync(c.Noura, first);
        await AssertMarksAsync(c.Noura, "READER: TIME:");
        await AssertMarksAsync(hind, "READER:New TIME:New");

        // One is changed and one is added.
        JsonElement read = await OnlyIepAsync(w.Huda, w.Student);
        await ReadAsync(TryPutAsync(w.Huda, iep, $"accommodations/{Id(Accommodations(read).Single(a => Text(a.GetProperty("accommodation"), "code") == "TIME"))}",
            new { forAllSubjects = true, note = "10 دقائق" }));
        JsonElement second = Assert.Single(await ListAsync(c.Noura, MyClasses));
        Assert.Equal("READER: TIME:Changed", Marked(second));
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(seat)));
        await AssertMarksAsync(c.Noura, "READER: SEAT:New TIME:Changed");

        // What came after the page was read stays marked, and an older page does not take anything back.
        await LookAsync(c.Noura, second);
        await AssertMarksAsync(c.Noura, "READER: SEAT:New TIME:");
        await LookAsync(c.Noura, first);
        await AssertMarksAsync(c.Noura, "READER: SEAT:New TIME:");

        // A time that is ahead does not hide what is still to come.
        await SeenAsync(c.Noura, w.Student, Factory.Clock.GetUtcNow().AddDays(30));
        await AssertMarksAsync(c.Noura, "READER: SEAT: TIME:");
        await ReadAsync(TryPutAsync(w.Huda, iep, $"accommodations/{Id(Accommodations(await OnlyIepAsync(w.Huda, w.Student))[0])}", new { forAllSubjects = true, note = "جديد" }));
        await AssertMarksAsync(c.Noura, "READER:Changed SEAT: TIME:");
        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from iep.accommodation_looks"));
    }

    [Fact]
    public async Task Looking_IsCheckedAndKeptOnce_AndPassesOverStudentsOfOthers()
    {
        using SectionWorld w = await SectionWorldAsync();
        using ClassWorld c = await ClassWorldAsync(w);
        (HttpClient free, _) = await TeacherAsync(w, c.School, "free", Riyadh);
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(await AccommodationAsync(w, "TIME"))));
        await ActivateAsync(w, iep);
        JsonElement view = await GetAsync(c.Noura, ClassUrl(w.Student));

        await AssertInvalidAsync(c.Noura.PostAsJsonAsync(TestApi.Url(Seen), new { }), "seen");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Noura.PostAsJsonAsync(TestApi.Url(Seen), new { seen = new object?[] { null } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Noura.PostAsJsonAsync(TestApi.Url(Seen), new { seen = new[] { new { studentId = w.Student } } })).StatusCode);
        await LookAsync(free, view);
        await LookAsync(w.Huda, view);
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from iep.accommodation_looks"));

        await Task.WhenAll(LookAsync(c.Noura, view), LookAsync(c.Noura, view));
        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from iep.accommodation_looks"));
        await AssertMarksAsync(c.Noura, "TIME:");
    }

    [Fact]
    public async Task ATeacherOnTheCareTeam_KeepsTheView_AndHasNoLineOnTheHomePage()
    {
        using SectionWorld w = await SectionWorldAsync();
        using ClassWorld c = await ClassWorldAsync(w);
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", ForAll(await AccommodationAsync(w, "TIME"))));
        await ActivateAsync(w, iep);
        Assert.Single(await ListAsync(c.Noura, MyClasses));

        await AddMemberAsync(w.Huda, w.Student, c.School.Noura);
        Assert.Equal("Active", Text(await OnlyIepAsync(c.Noura, w.Student), "status"));
        Assert.Equal("TIME:New", Marked(await GetAsync(c.Noura, ClassUrl(w.Student))));
        Assert.Empty(await ListAsync(c.Noura, MyClasses));

        await RemoveMemberAsync(w.Huda, w.Student, c.School.Noura);
        Assert.Single(await ListAsync(c.Noura, MyClasses));
    }

    private static async Task SetZoneAsync(SectionWorld w, Guid branch, string zone) =>
        Assert.Equal(HttpStatusCode.OK, (await SetAsync(w.Ahmed, $"localization.timeZone/branches/{branch}", zone)).StatusCode);

    private Task<string> FirstDayAsync(Guid term) =>
        Factory.ScalarAsync<string>("select \"StartDate\"::text from education.academic_terms where \"Id\" = @term", ("term", term));

    private static async Task AssertMarksAsync(HttpClient client, string marks) =>
        Assert.Equal(marks, Marked(Assert.Single(await ListAsync(client, MyClasses))));

    /// <summary>As a page does once it has shown this.</summary>
    private static Task LookAsync(HttpClient client, JsonElement shown) =>
        SeenAsync(client, Id(shown.GetProperty("student")), shown.GetProperty("lastNewsAt").GetDateTimeOffset());

    private static Task SeenAsync(HttpClient client, Guid student, DateTimeOffset lastNewsAt) =>
        SendAsync(client, HttpMethod.Post, Seen, new { seen = new[] { new { studentId = student, lastNewsAt } } }, HttpStatusCode.NoContent);

    // ---- every route

    internal static string? NameOf(RouteEndpoint route) => route.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName;

    /// <summary>Sends a request to the route that its validator lets through.</summary>
    internal static async Task<HttpResponseMessage> CallAsync(HttpClient client, RouteEndpoint route, Guid student, JsonElement iep)
    {
        string url = Parameter().Replace(route.RoutePattern.RawText!, p => p.Groups[1].Value switch
        {
            "id" => Id(iep).ToString(),
            "studentId" => student.ToString(),
            "section" => "BehaviourPlan",
            _ => Guid.CreateVersion7().ToString(),
        });
        HttpMethod method = new(route.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods[0]);
        using HttpRequestMessage request = new(method, TestApi.Url(url));
        if (NameOf(route) is { } name && name.StartsWith("Iep.Attach", StringComparison.Ordinal))
        {
            ByteArrayContent file = new(Pdf);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            request.Content = new MultipartFormDataContent { { file, "file", "file.pdf" } };
        }
        else if (method == HttpMethod.Post || method == HttpMethod.Put)
        {
            JsonObject body = EveryField(iep);

            // The points of a Pending objective say its domain.
            _ = NameOf(route) == "Iep.WritePendingObjective" && body.Remove("domainId");
            request.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(request);
    }

    /// <summary>A valid value for every field that a route of the IEP takes, so that none is refused before it asks who the caller is.</summary>
    private static JsonObject EveryField(JsonElement iep)
    {
        var id = Guid.CreateVersion7();
        object text = new { ar = "نص", en = "Text" };
        const string date = "2026-01-01";
        JsonObject body = JsonSerializer.SerializeToNode(new
        {
            ageRangeId = id, templateId = id, domainId = id, objectiveId = id, pointIds = new[] { id }, userId = id, serviceId = id, providerId = id,
            responsibleId = id, accommodationId = id, sessionFormId = id, strategyIds = new[] { id },
            strengths = text, needs = text, instruction = text, wording = Words(),
            objective = new { measurementType = "Rating", target = 8, masteryRule = new { sessions = 3, consecutive = true }, pointIds = new[] { id } },
            text = "نص", reason = "سبب", baseline = 5, baselineOn = date, sessionsPerWeek = 2, sessionMinutes = 45, mode = "Individual", totalSessions = 10,
            confirmedDays = new[] { date }, endDate = date, goal = "نص", activities = "نص", forAllSubjects = true, kind = "FullInclusion", section = "BehaviourPlan",
            behaviour = "نص", likelyReason = "Attention", replacementBehaviour = "نص", whatToDo = "نص", type = "NextStage", expectedDate = date,
            description = "نص", dueDate = date, isDone = true, contactHow = "نص", heldOn = date, participants = "نص", topic = "نص", attendees = "نص",
            guardianSees = GoalsAndServices, isShown = true, objectiveIds = new[] { id }, reviewedOn = date, recommendations = "نص", decisions = new[] { new { goalId = id, decision = "Continue" } },
            firstDay = date, lastDay = date, note = "نص",
        })!.AsObject();
        body["settings"] = JsonSerializer.SerializeToNode(SettingsWith(iep, _ => { }))!["settings"]!.DeepClone();
        return body;
    }

    [GeneratedRegex(@"\{(\w+)(?::\w+)?\}")]
    private static partial Regex Parameter();
}
