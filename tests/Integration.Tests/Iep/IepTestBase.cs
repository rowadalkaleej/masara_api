using BuildingBlocks.Persistence;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.Json;

namespace Integration.Tests.Iep;

/// <summary>
/// What the tests of the IEPs share. A test starts with <see cref="SectionTestBase.SectionWorldAsync"/>: Salem in Riyadh with
/// autism on file and a started educational diagnosis. Huda is the Supervisor in Riyadh and Omar the one in Jeddah, Layla is the
/// Head Supervisor and Mohamed a specialist. The test adds what the catalog links (<see cref="ObjectiveAsync"/>), and then
/// <see cref="DraftAsync"/> gives Salem a care team, an approved Eligible diagnosis and the Draft IEP that comes of it.
/// </summary>
public abstract class IepTestBase(ApiFactory factory) : ApprovalTestBase(factory)
{
    protected const string IepNotFound = "iep.ieps.not_found";
    protected const string StudentIepsNotFound = "iep.students.not_found";
    protected const string DraftCreatedKey = "iep.draft_created";

    protected const string Years = "/api/v1/education/academic-years";

    private static readonly string[] ProgressOnly = ["Progress"];

    protected static string IepsOf(Guid student) => $"/api/v1/iep/students/{student}/ieps";

    protected static string IepUrl(Guid iep) => $"/api/v1/iep/ieps/{iep}";

    /// <summary>Where a notification about the IEP leads.</summary>
    protected static string IepLink(JsonElement iep) => $"/iep/ieps/{Id(iep)}";

    // ---- the catalog, by Layla

    /// <summary>An entry with the names "مدخل CODE" and "Entry CODE". A session form is published.</summary>
    internal static async Task<Guid> EntryAsync(SectionWorld w, string list, string code, Guid? parentId = null, object? attributes = null, object? links = null)
    {
        Guid entry = Id(await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/{list}",
            new { code, nameAr = $"مدخل {code}", nameEn = $"Entry {code}", parentId, attributes, links }, HttpStatusCode.Created));
        if (list == "session-forms")
        {
            await w.Layla.PublishSessionFormAsync(entry);
        }

        return entry;
    }

    /// <summary>The domain COM, which EYE, WORDS and NAME belong to.</summary>
    internal static async Task<Guid> DomainAsync(SectionWorld w) =>
        (await GetAsync(w.Layla, $"{Catalog}/skill-areas/{w.Entries.SkillArea}")).GetProperty("parentId").GetGuid();

    internal static async Task<Guid> GoalAsync(SectionWorld w, string code = "GOAL") => await EntryAsync(w, "goals", code, await DomainAsync(w));

    /// <summary>An objective linked to these skill items, with the wording "في الفصل" / "In class" and "8 من 10" / "8 of 10".</summary>
    /// <param name="change">Adds to its attributes, or changes them.</param>
    internal static Task<Guid> ObjectiveAsync(SectionWorld w, string code, Guid goal, Guid[] skillItems, Action<JsonObject>? change = null)
    {
        JsonObject attributes = new()
        {
            ["condition"] = new JsonObject { ["ar"] = "في الفصل", ["en"] = "In class" },
            ["criterion"] = new JsonObject { ["ar"] = "8 من 10", ["en"] = "8 of 10" },
        };
        change?.Invoke(attributes);
        return EntryAsync(w, "objectives", code, goal, attributes, new { skillItems });
    }

    /// <summary>Saves an entry as its edit form does: as it is, but for its attributes, its names or the Age ranges it is linked
    /// to.</summary>
    internal static async Task EditEntryAsync(
        SectionWorld w, string url, Action<JsonObject>? change = null, string? nameEn = null, Guid[]? ageRanges = null)
    {
        JsonElement entry = await GetAsync(w.Layla, url);
        JsonObject attributes = JsonNode.Parse(entry.GetProperty("attributes").GetRawText())!.AsObject();
        change?.Invoke(attributes);
        await SendAsync(w.Layla, HttpMethod.Put, url, new
        {
            nameAr = Text(entry, "nameAr"),
            nameEn = nameEn ?? Text(entry, "nameEn"),
            parentId = entry.GetProperty("parentId").Deserialize<Guid?>(),
            attributes,
            links = ageRanges is null ? null : new { ageRanges },
        }, HttpStatusCode.OK);
    }

    internal static Task<Guid> AgeRangeAsync(SectionWorld w, string code, int startMonths, int endMonths) =>
        EntryAsync(w, "age-ranges", code, attributes: new { startMonths, endMonths });

    /// <summary>A template that differs from the standard one in every setting.</summary>
    internal static async Task<Guid> TemplateAsync(SectionWorld w, string code, params Guid[] ageRanges)
    {
        Guid template = await EntryAsync(w, "iep-templates", code, attributes: new
        {
            length = "Months", lengthMonths = 6, noticeDays = 10, graceDays = 3,
            behaviourPlan = "Shown", transitionPlan = "Hidden", familyRole = "Required", consultation = "Shown",
            sessionsWithoutImprovement = 5, daysWithoutSession = 15, followUpCheckDays = 40,
            masteryRule = new { sessions = 2, consecutive = false }, guardianSees = ProgressOnly,
        });
        if (ageRanges.Length > 0)
        {
            await EditEntryAsync(w, $"{Catalog}/iep-templates/{template}", ageRanges: ageRanges);
        }

        return template;
    }

    internal static async Task<Guid> SubjectAsync(SectionWorld w, string code) => Id(await SendAsync(
        w.Ahmed, HttpMethod.Post, "/api/v1/education/subjects", new { code, nameAr = $"مادة {code}", nameEn = $"Subject {code}" }, HttpStatusCode.Created));

    /// <summary>A skill item of Speech that every student is offered.</summary>
    internal static async Task<Guid> StandardItemAsync(SectionWorld w, string code, Guid skillArea, string type = "Rating")
    {
        Guid item = await EntryAsync(w, "skill-items", code, skillArea, new { type, discipline = w.Entries.Speech });
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/standard-set/{item}", null, HttpStatusCode.NoContent);
        return item;
    }

    // ---- the diagnosis and the draft that comes of it

    /// <summary>Huda approves what Mohamed signed as Eligible, with every weak point for the IEP: NAME (No) first, then EYE (6 of
    /// 10) and WORDS (19 of 20). Nothing is delivered yet.</summary>
    internal static async Task ApproveForIepAsync(SectionWorld w, HttpClient? supervisor = null)
    {
        Submitted s = await SubmitAsync(w);
        await ReadAsync(TryApproveAsync(supervisor ?? w.Huda, w.Diagnosis, Approval(
            w.World.Catalog.Developmental, [Propose(s.Name, "AddToIep", 1), Propose(s.Eye, "AddToIep", 2), Propose(s.Words, "AddToIep", 3)])));
    }

    /// <summary>The Draft IEP of Salem as Huda reads it, once <see cref="ApproveForIepAsync"/> is delivered.</summary>
    internal async Task<JsonElement> DraftAsync(SectionWorld w)
    {
        await ApproveForIepAsync(w);
        await DrainOutboxAsync();
        return await OnlyIepAsync(w.Huda, w.Student);
    }

    /// <summary>Huda fills, signs and approves the section of Speech with these ratings, all for the IEP, the first one first.</summary>
    internal async Task<JsonElement> DraftWithRatingsAsync(SectionWorld w, params (Guid SkillItem, int Rating)[] ratings)
    {
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech);
        await ReadAsync(TrySaveAsync(w.Huda, Id(section), [.. ratings.Select(r => Answer(Id(ItemOf(section, r.SkillItem)), rating: r.Rating))]));
        object[] decisions = [.. ratings.Select((r, i) => Propose(Id(ItemOf(section, r.SkillItem)), "AddToIep", i + 1))];
        await ReadAsync(TrySignWithAsync(w.Huda, Id(section), decisions));
        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, decisions)));
        await DrainOutboxAsync();
        return await OnlyIepAsync(w.Huda, w.Student);
    }

    /// <summary>For a test in which what a route does besides would be in the way: the edits of an activation (<see cref="ActivateAsync"/>), or
    /// the messages of an end. An Active IEP gets dates: from today, for 200 days. An ended one gets who, when and how, and an open one has
    /// none of these.</summary>
    protected Task SetStatusAsync(Guid iep, string status) => Factory.ExecuteAsync("""
        update iep.ieps set "Status" = @status,
            "StartDate" = case when @status = 'Active' then coalesce("StartDate", @start) else "StartDate" end,
            "EndDate" = case when @status = 'Active' then coalesce("EndDate", @end) else "EndDate" end,
            "EndedAt" = case when @status in ('Completed', 'Cancelled') then now() end,
            "EndedBy" = case when @status in ('Completed', 'Cancelled') then "CreatedBy" end,
            "EndedHow" = case @status when 'Completed' then 'ByHand' when 'Cancelled' then 'Cancelled' end,
            "CancelReason" = case @status when 'Cancelled' then 'By mistake' end
        where "Id" = @id
        """, ("status", status), ("id", iep), ("start", DateOnly.FromDateTime(InRiyadh.Date)), ("end", DateOnly.FromDateTime(InRiyadh.Date).AddDays(200)));

    // ---- activating it

    protected static readonly string[] GoalsAndServices = ["GoalsAndObjectives", "Services"];

    /// <summary>Activates it with these choices for the guardian, <see cref="GoalsAndServices"/> when none are given.</summary>
    protected static Task<HttpResponseMessage> TryActivateAsync(
        HttpClient client, JsonElement iep, string? endDate = null, string[]? guardianSees = null, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{IepUrl(Id(iep))}/activate", new { endDate, guardianSees = guardianSees ?? GoalsAndServices }, version);

    /// <summary>The same with the confirmation that this Active IEP is completed with it.</summary>
    protected static Task<HttpResponseMessage> TryActivateNextAsync(HttpClient client, JsonElement next, Guid ends, string? endDate, string[]? guardianSees = null) =>
        SendVersionedAsync(
            client, HttpMethod.Post, $"{IepUrl(Id(next))}/activate", new { endDate, guardianSees = guardianSees ?? GoalsAndServices, endsIepId = ends }, null);

    /// <summary>What a Supervisor sees before they activate it.</summary>
    protected static Task<JsonElement> ActivationAsync(HttpClient client, JsonElement iep) => GetAsync(client, $"{IepUrl(Id(iep))}/activation");

    /// <summary>Adds what an activation needs and the IEP does not have: a placement, a service of Mohamed's with two sessions a week, and an
    /// objective in his own words, "Counts to ten", that Huda approved.</summary>
    internal static async Task<JsonElement> ReadyAsync(SectionWorld w, JsonElement iep)
    {
        iep = await GetAsync(w.Huda, IepUrl(Id(iep)));
        if (!ObjectivesOf(iep).Any(o => !Is(o, "isPending") && !IsNull(o, "responsible")))
        {
            iep = await ReadAsync(TryWriteForAsync(
                w.Mohamed, iep,
                new { wording = Words(new { ar = "يعد إلى عشرة", en = "Counts to ten" }), pointIds = Array.Empty<Guid>(), domainId = await DomainAsync(w) }));
            iep = await ReadAsync(TryApproveObjectiveAsync(w.Huda, iep, Own(iep, "Counts to ten")));
        }

        if (IsNull(iep, "placement"))
        {
            iep = await ReadAsync(TryPutAsync(w.Huda, iep, "placement", new { kind = "FullInclusion" }));
        }

        if (iep.GetProperty("services").GetProperty("sessionServices").GetArrayLength() == 0)
        {
            Guid service = await IepServiceTestBase.ServiceAsync(w, $"R{Guid.CreateVersion7().ToString("N")[^8..].ToUpperInvariant()}");
            iep = await ReadAsync(SendVersionedAsync(
                w.Huda, HttpMethod.Post, $"{IepUrl(Id(iep))}/session-services", new { serviceId = service, providerId = w.MohamedId, mode = "Individual" }, null));
        }

        return iep;
    }

    /// <summary>The IEP once Huda activated it for 200 days, with what it needed for that (<see cref="ReadyAsync"/>).</summary>
    internal async Task<JsonElement> ActivateAsync(SectionWorld w, JsonElement iep) =>
        await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, iep), InDays(200)));

    // ---- ending it

    protected static Task<HttpResponseMessage> TryCompleteAsync(HttpClient client, JsonElement iep, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{IepUrl(Id(iep))}/complete", null, version);

    protected static Task<HttpResponseMessage> TryCancelIepAsync(HttpClient client, JsonElement iep, string? reason = "أُنشئت بالخطأ.", uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{IepUrl(Id(iep))}/cancel", new { reason }, version);

    /// <param name="confirmed">For an earlier day: how many sessions the Supervisor was told of.</param>
    protected static Task<HttpResponseMessage> TryMoveEndAsync(
        HttpClient client, JsonElement iep, string? endDate, uint? version = null, int? confirmed = null) =>
        TryPutAsync(client, iep, "end-date", new { endDate, confirmedSessions = confirmed }, version);

    // ---- after it, and beside it

    /// <summary>The next IEP as the answer has it, once the Active one was prepared from.</summary>
    protected static Task<JsonElement> PrepareNextAsync(HttpClient client, JsonElement iep) => ReadAsync(TryPrepareNextAsync(client, iep), HttpStatusCode.Created);

    protected static Task<HttpResponseMessage> TryPrepareNextAsync(HttpClient client, JsonElement iep, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{IepUrl(Id(iep))}/next", null, version);

    protected static Task<HttpResponseMessage> TryReopenAsync(HttpClient client, JsonElement iep, string? endDate, string? reason = "أُغلقت مبكرا.", uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{IepUrl(Id(iep))}/reopen", new { reason, endDate }, version);

    protected static Task<HttpResponseMessage> TryDeleteDraftAsync(HttpClient client, JsonElement iep, string? reason = "أُنشئت بالخطأ.", uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{IepUrl(Id(iep))}/delete", new { reason }, version);

    protected static Task<HttpResponseMessage> TryMakeDraftAsync(HttpClient client, Guid student) => client.PostAsync(TestApi.Url(IepsOf(student)), null);

    /// <summary>Answers each once those before it wait for the lock of the student's IEPs, so they get it in this order.</summary>
    internal Task<HttpResponseMessage[]> InTurnAsync(SectionWorld w, params Func<Task<HttpResponseMessage>>[] requests) =>
        Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.student_ieps", w.Student))], requests);

    /// <summary>Answers it once another change is saved, which had the lock of the student's IEPs when it came.</summary>
    /// <param name="change">What the other one does, in SQL that knows the student as <c>@student</c>.</param>
    internal Task<HttpResponseMessage> AfterAnotherChangeAsync(SectionWorld w, string change, Func<Task<HttpResponseMessage>> request) =>
        Factory.SendWhileAnotherCommitsAsync(
            $"select pg_advisory_xact_lock(@key); {change}", [("key", AdvisoryLocks.Key("iep.student_ieps", w.Student)), ("student", w.Student)], request);

    /// <summary>The job that completes the IEPs whose grace period ran out.</summary>
    protected Task RunCompletionsAsync() => RunJobAsync("iep.completions");

    /// <summary>Someone of the branch in Riyadh, after the clock moved on.</summary>
    protected Task<HttpClient> LaterAsync(string name) => Factory.SignInAsync($"{name}@masara.test", NewPassword, Riyadh);

    // ---- editing it

    /// <summary>Changes a part of the IEP, over the version the client knows; null for none.</summary>
    protected static Task<HttpResponseMessage> TryPutAsync(HttpClient client, JsonElement iep, string part, object body, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Put, $"{IepUrl(Id(iep))}/{part}", body, version);

    protected static Task<HttpResponseMessage> TryStartIepAsync(HttpClient client, JsonElement iep, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{IepUrl(Id(iep))}/start", null, version);

    /// <summary>The settings of the IEP as the form sends them, but for what <paramref name="change"/> does.</summary>
    protected static object SettingsWith(JsonElement iep, Action<JsonObject> change)
    {
        JsonObject settings = JsonNode.Parse(iep.GetProperty("settings").GetRawText())!.AsObject();
        settings.Remove("changedByHand");
        change(settings);
        return new { settings };
    }

    protected static string[] ChangedByHand(JsonElement iep) => Strings(iep.GetProperty("settings"), "changedByHand");

    /// <summary>Both names of the Day off, as "إجازة / Day off in English"; null when it is none.</summary>
    protected static string? DayOffIn(JsonElement of) =>
        of.GetProperty("dayOffNameAr").GetString() is { } name ? $"{name} / {of.GetProperty("dayOffNameEn").GetString()}"
        : of.GetProperty("dayOffNameEn").GetString();

    protected const string Holiday = "إجازة / " + SchoolWorld.DayOffEn;

    protected static string[] Strings(JsonElement of, string property) => [.. of.GetProperty(property).EnumerateArray().Select(s => s.GetString()!)];

    // ---- its objectives

    /// <summary>The point with this name, whether an objective covers it or not.</summary>
    protected static JsonElement PointNamed(JsonElement iep, string nameEn) =>
        Services(iep, "academicServices").Concat(Services(iep)).SelectMany(g => g.GetProperty("pointsWithoutObjective").EnumerateArray())
            .Concat(ObjectivesOf(iep).SelectMany(o => o.GetProperty("points").EnumerateArray())).First(p => Text(p, "nameEn") == nameEn);

    protected static Guid[] PointIds(JsonElement iep, params string[] names) => [.. names.Select(n => Id(PointNamed(iep, n)))];

    protected static string OfferUrl(JsonElement iep, params string[] points) =>
        $"{IepUrl(Id(iep))}/objective-offer?{string.Join('&', PointIds(iep, points).Select(p => $"points={p}"))}";

    protected static Task<JsonElement> OfferAsync(HttpClient client, JsonElement iep, params string[] points) => GetAsync(client, OfferUrl(iep, points));

    protected static string[] CodesOf(JsonElement offer, string list = "objectives") => [.. offer.GetProperty(list).EnumerateArray().Select(o => Text(o, "code")!)];

    protected static Task<HttpResponseMessage> TryAddObjectiveAsync(HttpClient client, JsonElement iep, Guid objective, string[] points, uint? version = null) =>
        SendVersionedAsync(
            client, HttpMethod.Post, $"{IepUrl(Id(iep))}/objectives", new { objectiveId = objective, pointIds = PointIds(iep, points) }, version);

    protected static Task<HttpResponseMessage> TryMasterAsync(HttpClient client, JsonElement iep, JsonElement objective, string? reason = null, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{IepUrl(Id(iep))}/objectives/{Id(objective)}/master", new { reason }, version);

    protected static Task<HttpResponseMessage> TryReopenObjectiveAsync(HttpClient client, JsonElement iep, JsonElement objective, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{IepUrl(Id(iep))}/objectives/{Id(objective)}/reopen", null, version);

    /// <summary>The objective of the IEP that has the wording "Entry CODE" and is not stopped.</summary>
    protected static JsonElement ObjectiveNamed(JsonElement iep, string code) =>
        ObjectivesOf(iep).Single(o => Text(o.GetProperty("performance"), "en") == $"Entry {code}" && IsNull(o, "stop"));

    /// <summary>Why a target changes, when a test says nothing else.</summary>
    protected const string TargetReason = "تقدّم أسرع من المتوقع.";

    /// <summary>Saves the objective as its form does: as it is, but for what <paramref name="change"/> does.</summary>
    /// <param name="reason">Needed when the target of an Active IEP changes, and else ignored.</param>
    protected static Task<HttpResponseMessage> TryEditObjectiveAsync(
        HttpClient client, JsonElement iep, JsonElement objective, Action<JsonObject> change, string? reason = TargetReason)
    {
        JsonObject values = [];
        foreach (string field in new[] { "measurementType", "unit", "direction", "target", "trials", "minimumAttempts", "masteryRule", "priority" })
        {
            values[field] = JsonNode.Parse(objective.GetProperty(field).GetRawText());
        }

        values["strategyId"] = IsNull(objective, "suggestedStrategy") ? null : Id(objective.GetProperty("suggestedStrategy"));
        values["pointIds"] = new JsonArray([.. objective.GetProperty("points").EnumerateArray().Select(p => (JsonNode)Id(p))]);
        change(values);
        return TryPutAsync(client, iep, $"objectives/{Id(objective)}", new { objective = values, reason });
    }

    protected static Task<HttpResponseMessage> TryGiveToAsync(HttpClient client, JsonElement iep, JsonElement objective, Guid? user) =>
        TryPutAsync(client, iep, $"objectives/{Id(objective)}/responsible", new { userId = user });

    protected static Task<HttpResponseMessage> TryCorrectBaselineAsync(
        HttpClient client, JsonElement iep, JsonElement objective, decimal? baseline, string? on, string? reason = "أعيد القياس.") =>
        TryPutAsync(client, iep, $"objectives/{Id(objective)}/baseline", new { baseline, baselineOn = on, reason });

    protected static Task<HttpResponseMessage> TryStopAsync(HttpClient client, JsonElement iep, JsonElement objective, string? reason = "لم يعد مناسبا.") =>
        SendVersionedAsync(client, HttpMethod.Post, $"{IepUrl(Id(iep))}/objectives/{Id(objective)}/stop", new { reason }, null);

    protected static Task<HttpResponseMessage> TryRemoveAsync(HttpClient client, JsonElement iep, JsonElement objective, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Delete, $"{IepUrl(Id(iep))}/objectives/{Id(objective)}", null, version);

    // ---- its Pending objectives

    /// <summary>"Tells a story", in both languages, but for the parts that are given.</summary>
    protected static object Words(object? performance = null, object? condition = null, object? criterion = null) => new
    {
        performance = performance ?? new { ar = "يروي قصة", en = "Tells a story" },
        condition = condition ?? new { ar = "أمام زملائه", en = "In front of classmates" },
        criterion = criterion ?? new { ar = "في ٣ من ٤ محاولات", en = "In 3 of 4 tries" },
    };

    /// <summary>Writes "Tells a story", or the other wording, for the points with these names.</summary>
    protected static Task<HttpResponseMessage> TryWriteAsync(HttpClient client, JsonElement iep, string[] points, object? wording = null) =>
        TryWriteForAsync(client, iep, new { wording = wording ?? Words(), pointIds = PointIds(iep, points) });

    protected static Task<HttpResponseMessage> TryWriteForAsync(HttpClient client, JsonElement iep, object body, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{IepUrl(Id(iep))}/pending-objectives", body, version);

    protected static Task<HttpResponseMessage> TryRewordAsync(HttpClient client, JsonElement iep, JsonElement objective, object? wording = null) =>
        TryPutAsync(client, iep, $"objectives/{Id(objective)}/wording", new { wording = wording ?? Words() });

    protected static Task<HttpResponseMessage> TryApproveObjectiveAsync(HttpClient client, JsonElement iep, JsonElement objective, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{IepUrl(Id(iep))}/objectives/{Id(objective)}/approve", null, version);

    protected static Task<HttpResponseMessage> TryRejectObjectiveAsync(
        HttpClient client, JsonElement iep, JsonElement objective, string? reason = "الهدف واسع جدا.", uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{IepUrl(Id(iep))}/objectives/{Id(objective)}/reject", new { reason }, version);

    /// <summary>The objective of the IEP in own words with this performance.</summary>
    protected static JsonElement Own(JsonElement iep, string performance = "Tells a story") =>
        ObjectivesOf(iep).Single(o => !IsNull(o, "ownText") && Text(o.GetProperty("performance"), "en") == performance);

    protected static string? StateOf(JsonElement objective) => Text(objective.GetProperty("ownText"), "state");

    protected static decimal? NumberOf(JsonElement of, string property) => IsNull(of, property) ? null : of.GetProperty(property).GetDecimal();

    // ---- its history

    protected static Task<JsonElement[]> HistoryAsync(HttpClient client, JsonElement iep) => ItemsAsync(client, $"{IepUrl(Id(iep))}/history?pageSize=100");

    /// <summary>The changes of a line by field, each value as the text it has in English or in both languages.</summary>
    protected static (string? Field, string? Before, string? After)[] ChangesOf(JsonElement line) =>
        [.. line.GetProperty("changes").EnumerateArray().Select(c => (Text(c, "field"), Shown(c.GetProperty("before")), Shown(c.GetProperty("after"))))];

    private static string? Shown(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : Text(value, "value") ?? Text(value, "en");

    protected static Task<JsonElement[]> ListIepsAsync(HttpClient client, Guid student) => ListAsync(client, IepsOf(student));

    /// <summary>The one IEP of the student.</summary>
    protected static async Task<JsonElement> OnlyIepAsync(HttpClient client, Guid student) =>
        await GetAsync(client, IepUrl(Id(Assert.Single(await ListIepsAsync(client, student)))));

    // ---- reading an IEP

    protected static JsonElement[] Services(JsonElement iep, string kind = "skillServices") => [.. iep.GetProperty(kind).EnumerateArray()];

    protected static JsonElement[] ObjectivesOf(JsonElement iep) =>
        [.. Services(iep, "academicServices").Concat(Services(iep)).SelectMany(g => g.GetProperty("objectives").EnumerateArray())];

    protected static string[] Points(JsonElement of, string property = "points") => [.. of.GetProperty(property).EnumerateArray().Select(p => Text(p, "nameEn")!)];

    /// <summary>The names of the points without an objective.</summary>
    protected static string[] Uncovered(JsonElement iep) =>
        [.. Services(iep, "academicServices").Concat(Services(iep)).SelectMany(g => Points(g, "pointsWithoutObjective"))];

    protected static (string? Ar, string? En) Both(JsonElement text) => (Text(text, "ar"), Text(text, "en"));

    protected static (int Sessions, bool Consecutive) MasteryOf(JsonElement of) =>
        (of.GetProperty("masteryRule").GetProperty("sessions").GetInt32(), of.GetProperty("masteryRule").GetProperty("consecutive").GetBoolean());

    /// <summary>Moves the clock on to this moment in Riyadh. Whoever signed in before has to sign in again.</summary>
    protected void MoveToDate(string date, int hour) => Factory.Clock.Advance(
        new DateTimeOffset(DateTime.Parse(date, CultureInfo.InvariantCulture).AddHours(hour), TimeSpan.FromHours(3)) - Factory.Clock.GetUtcNow());

    /// <summary>The current academic year of every branch.</summary>
    internal static async Task YearAsync(SectionWorld w, string startDate, string endDate, params (string Name, string Start, string End)[] terms)
    {
        Guid year = Id(await SendAsync(w.Ahmed, HttpMethod.Post, Years, new { nameAr = "العام", nameEn = "Year", startDate, endDate }, HttpStatusCode.Created));
        foreach ((string name, string start, string end) in terms)
        {
            await SendAsync(w.Ahmed, HttpMethod.Post, $"{Years}/{year}/terms", new { nameAr = name, nameEn = name, startDate = start, endDate = end }, HttpStatusCode.OK);
        }

        await SendAsync(w.Ahmed, HttpMethod.Post, $"{Years}/{year}/activate", new { }, HttpStatusCode.OK);
    }
}
