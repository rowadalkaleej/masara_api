using System.Net;
using System.Text.Json;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 72: filling a diagnosis section, with its answers, tool results, items and outside
/// report.</summary>
public sealed class SectionWorkTests(ApiFactory factory) : SectionTestBase(factory)
{
    private const string Centre = "مركز النور للتأهيل";

    [Fact]
    public async Task TheForm_IsSavedWhole_AndAnItemThatIsNotNamedKeepsItsAnswer()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        (Guid eye, Guid words, Guid name) = (Id(ItemOf(section, w.Entries.Eye)), Id(ItemOf(section, w.Entries.Words)), Id(ItemOf(section, w.Entries.Name)));

        JsonElement first = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section),
            [Answer(eye, rating: 7, note: "ينظر إلى المتحدث", isNoteInternal: true), Answer(words, value: 12.5)],
            [Tool(w.Entries.Articulation, "2026-10-01", ("Total", "12"), ("left ear", "40 dB"))],
            " يتواصل بصريًا ", "ينتبه", "النطق", "للفريق فقط", isNoteInternal: true, Version(section)));

        Assert.NotEqual(Version(section), Version(first));
        Assert.Equal(("يتواصل بصريًا", "ينتبه", "النطق", "للفريق فقط", true),
            (Text(first, "observations"), Text(first, "strengths"), Text(first, "needs"), Text(first, "note"), Is(first, "isNoteInternal")));
        JsonElement tool = Assert.Single(first.GetProperty("tools").EnumerateArray());
        Assert.Equal(("ARTIC", "2026-10-01"), (Text(tool.GetProperty("tool"), "code"), Text(tool, "appliedOn")));
        Assert.Equal([("Total", "12"), ("left ear", "40 dB")], tool.GetProperty("scores").EnumerateArray().Select(s => (Text(s, "name"), Text(s, "value"))));

        // Only an answer changes: the version is new all the same. The texts and tools that are not sent are gone.
        JsonElement second = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(words, value: 0), Answer(name, note: "يقول اسمه")], version: Version(first)));

        Assert.NotEqual(Version(first), Version(second));
        JsonElement read = await GetAsync(w.Huda, SectionUrl(Id(section)));
        Assert.Equal(second.GetProperty("items").GetRawText(), read.GetProperty("items").GetRawText());
        Assert.Equal((7, "ينظر إلى المتحدث", true),
            (ItemOf(read, w.Entries.Eye).GetProperty("rating").GetInt32(), Text(ItemOf(read, w.Entries.Eye), "note"), Is(ItemOf(read, w.Entries.Eye), "isNoteInternal")));
        Assert.Equal(0m, ItemOf(read, w.Entries.Words).GetProperty("value").GetDecimal());
        Assert.Equal("يقول اسمه", Text(ItemOf(read, w.Entries.Name), "note"));
        Assert.All(["observations", "strengths", "needs", "note"], p => Assert.True(IsNull(read, p), p));
        Assert.Empty(read.GetProperty("tools").EnumerateArray());

        // A note is no answer.
        JsonElement summary = Assert.Single(SectionsOf(await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis))));
        Assert.Equal((2, 3), (summary.GetProperty("answered").GetInt32(), summary.GetProperty("itemCount").GetInt32()));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TrySaveAsync(w.Mohamed, Id(section), version: Version(first)));

        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(eye)]));
        Assert.True(IsNull(ItemOf(await GetAsync(w.Huda, SectionUrl(Id(section))), w.Entries.Eye), "rating"));
    }

    [Fact]
    public async Task TheForm_IsNotSaved_WithoutTheVersionItWasReadIn()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        object form = new { observations = "نص", isNoteInternal = false, tools = Array.Empty<object>(), answers = Array.Empty<object>() };
        Task<HttpResponseMessage> SaveAsync(HttpClient by, uint? version) => SendVersionedAsync(by, HttpMethod.Put, SectionUrl(Id(section)), form, version);

        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, SaveAsync(w.Mohamed, null));
        Assert.True(IsNull(await GetAsync(w.Mohamed, SectionUrl(Id(section))), "observations"));

        // Whoever may not save it is told that first.
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFoundCode, SaveAsync(w.Omar, null));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, NotYours, SaveAsync(w.Ahmed, null));

        Assert.Equal("نص", Text(await ReadAsync(SaveAsync(w.Mohamed, Version(section))), "observations"));
        await ReadAsync(TrySignAsync(w.Mohamed, Id(section)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, IsSigned, SaveAsync(w.Mohamed, null));
    }

    [Fact]
    public async Task AnAnswerThatDoesNotFitItsItem_IsRefused_AndNothingIsSaved()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        (Guid eye, Guid words, Guid name) = (Id(ItemOf(section, w.Entries.Eye)), Id(ItemOf(section, w.Entries.Words)), Id(ItemOf(section, w.Entries.Name)));
        Task<HttpResponseMessage> SendAnswerAsync(object answer) => TrySaveAsync(w.Mohamed, Id(section), [Answer(words, value: 3), answer], observations: "نص");

        foreach (object rating in new object[] { 11, -1, 5.5 })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.rating_out_of_range", SendAnswerAsync(Answer(eye, rating: rating)));
        }

        foreach (object other in new[] { Answer(eye, value: 3), Answer(name, rating: 3), Answer(name, value: 1) })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.answer_does_not_fit", SendAnswerAsync(other));
        }

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.answer_does_not_fit", TrySaveAsync(w.Mohamed, Id(section), [Answer(words, rating: 3)]));

        // The id of the catalog entry is not the id of the item on the section.
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.item_not_on_section", SendAnswerAsync(Answer(w.Entries.Eye, rating: 3)));

        JsonElement read = await GetAsync(w.Mohamed, SectionUrl(Id(section)));
        Assert.Equal(Version(section), Version(read));
        Assert.True(IsNull(read, "observations") && IsNull(ItemOf(read, w.Entries.Words), "value"));

        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(eye, rating: 0)]));
        Assert.Equal(10, ItemOf(await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(eye, rating: 10)])), w.Entries.Eye).GetProperty("rating").GetInt32());
    }

    [Fact]
    public async Task AnInvalidForm_NamesItsFieldsAsTheyWereSent()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        Guid[] items = [.. ItemsOf(section).Select(Id)];
        string tooLong = new('ن', 101);
        Task<HttpResponseMessage> SaveToolAsync(object tool) => TrySaveAsync(w.Mohamed, Id(section), tools: [Tool(w.Entries.Articulation, "2026-10-01", ("a", "b")), tool]);

        await AssertInvalidAsync(
            TrySaveAsync(w.Mohamed, Id(section), [Answer(items[0]), Answer(items[1]), Answer(items[2], note: new string('ن', 2001))],
                [Tool(w.Entries.Articulation, "2026-10-01", ("a", "b"), ("a", tooLong))]),
            "answers[2].note", "tools[0].scores[1].value");
        await AssertInvalidAsync(
            TrySaveAsync(w.Mohamed, Id(section), observations: new string('ن', 8001), strengths: new string('ن', 8001), needs: new string('ن', 8001), note: new string('ن', 2001)),
            "observations", "strengths", "needs", "note");
        await AssertInvalidAsync(SaveToolAsync(Tool(w.Entries.Articulation, "2026-10-01")), "tools[1].scores");
        await AssertInvalidAsync(SaveToolAsync(Tool(w.Entries.Articulation, "2026-10-01", [.. Enumerable.Repeat(("a", "b"), 31)])), "tools[1].scores");
        await AssertInvalidAsync(SaveToolAsync(Tool(w.Entries.Articulation, "2026-10-01", (tooLong, ""))), "tools[1].scores[0].name", "tools[1].scores[0].value");
        await AssertInvalidAsync(SaveToolAsync(Tool(w.Entries.Articulation, "2099-01-01", ("a", "b"))), "tools[1].appliedOn");
        await AssertInvalidAsync(SaveToolAsync(new { scores = new[] { new { name = "a", value = "b" } } }), "tools[1].toolId", "tools[1].appliedOn");
        await AssertInvalidAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(items[0]), Answer(items[0])]), "answers");
        await AssertInvalidAsync(SendVersionedAsync(w.Mohamed, HttpMethod.Put, SectionUrl(Id(section)), new { }, null), "tools", "answers", "isNoteInternal");

        // The longest that fit.
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(items[0], note: new string('ن', 2000))],
            [Tool(w.Entries.Articulation, "2026-10-01", [.. Enumerable.Repeat((tooLong[1..], tooLong[1..]), 30)])], new string('ن', 8000)));
    }

    [Fact]
    public async Task ATool_IsCheckedAgainstTheOfferWhenItIsAdded_AndNeverAgain()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid general = Id(await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/tools",
            new { code = "GENERAL", nameAr = "أداة عامة", nameEn = "General tool", attributes = new { discipline = w.Entries.Vision } }, HttpStatusCode.Created));

        // The catalog asks for a discipline now, so a tool without one is from before.
        await Factory.ExecuteAsync("update catalog.definitions set \"Attributes\" = \"Attributes\" - 'discipline' where \"Id\" = @id", ("id", general));
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/standard-set/{general}", null, HttpStatusCode.NoContent);
        Guid section = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId));
        string options = $"{SectionUrl(section)}/tool-options";

        // Those of the discipline, and those of no discipline.
        Assert.Equal(["ARTIC", "GENERAL"], (await ListAsync(w.Mohamed, options)).Select(t => Text(t, "code")));
        foreach (Guid other in new[] { w.Entries.ToolNotOffered, w.Entries.Iq, w.Entries.Eye, Guid.CreateVersion7() })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.tool_not_offered",
                TrySaveAsync(w.Mohamed, section, tools: [Tool(other, "2026-10-01", ("a", "b"))]));
        }

        await ReadAsync(TrySaveAsync(w.Mohamed, section, tools: [Tool(w.Entries.Articulation, "2026-10-01", ("a", "1")), Tool(general, "2026-10-02", ("b", "2"))]));
        await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/tools/{w.Entries.Articulation}/deactivate", null, HttpStatusCode.OK);
        Assert.Equal(["GENERAL"], (await ListAsync(w.Mohamed, options)).Select(t => Text(t, "code")));

        // One that is there stays, in the order sent, and may be there more than once.
        JsonElement saved = await ReadAsync(TrySaveAsync(w.Mohamed, section, tools:
            [Tool(general, "2026-10-02", ("b", "2")), Tool(w.Entries.Articulation, "2026-10-01", ("a", "3")), Tool(w.Entries.Articulation, "2026-11-01", ("a", "4"))]));
        Assert.Equal([("GENERAL", "2026-10-02", "2"), ("ARTIC", "2026-10-01", "3"), ("ARTIC", "2026-11-01", "4")],
            saved.GetProperty("tools").EnumerateArray().Select(t =>
                (Text(t.GetProperty("tool"), "code"), Text(t, "appliedOn"), Text(t.GetProperty("scores")[0], "value"))));

        // Once it is off the section, it is picked anew.
        await ReadAsync(TrySaveAsync(w.Mohamed, section));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.tool_not_offered",
            TrySaveAsync(w.Mohamed, section, tools: [Tool(w.Entries.Articulation, "2026-10-01", ("a", "1"))]));
    }

    [Fact]
    public async Task TheItems_AreEditedOnlyWithThePermission_WhichAnAdministratorGrants()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        Guid eye = Id(ItemOf(section, w.Entries.Eye));
        const string noPermission = "diagnosis.sections.items_permission";

        // Nobody has it at first, not even a Supervisor.
        foreach (HttpClient filler in new[] { w.Mohamed, w.Huda })
        {
            Assert.False(Is(await GetAsync(filler, SectionUrl(Id(section))), "canEditItems"));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, noPermission, TryRemoveItemAsync(filler, Id(section), eye));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, noPermission, TryAddItemsAsync(filler, Id(section), w.Entries.Eye));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, noPermission, filler.GetAsync(TestApi.Url($"{SectionUrl(Id(section))}/item-options")));
        }

        await GrantItemsEditAsync(w.Ahmed, w.MohamedId, Riyadh);

        // A role of the system can carry it as well.
        string supervisors = $"/api/v1/identity/roles/{await Factory.RoleIdAsync(Supervisor)}";
        string[] has = [.. (await GetAsync(w.Ahmed, supervisors)).GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!)];
        await SendAsync(w.Ahmed, HttpMethod.Put, $"{supervisors}/permissions", new { permissions = has.Append(ItemsEdit[0]) }, HttpStatusCode.OK);

        foreach (HttpClient filler in new[] { w.Mohamed, w.Huda })
        {
            Assert.True(Is(await GetAsync(filler, SectionUrl(Id(section))), "canEditItems"));
        }

        // The administrator who gives it away never fills a section.
        Assert.False(Is(await GetAsync(w.Ahmed, SectionUrl(Id(section))), "canEditItems"));
        Assert.Equal(2, ItemsOf(await ReadAsync(TryRemoveItemAsync(w.Mohamed, Id(section), eye))).Length);

        // The permission alone opens no section.
        await ReadAsync(TryAssignAsync(w.Huda, Id(section), null));
        Assert.False(Is(await GetAsync(w.Mohamed, SectionUrl(Id(section))), "canEditItems"));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, NotYours, TryAddItemsAsync(w.Mohamed, Id(section), w.Entries.Eye));
    }

    [Fact]
    public async Task AnItemAddedOrRemoved_LeavesWhoAndWhen_AlsoWhenItComesBack()
    {
        using SectionWorld w = await SectionWorldAsync();
        await GrantItemsEditAsync(w.Ahmed, w.MohamedId, Riyadh);
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        string options = $"{SectionUrl(Id(section))}/item-options";
        Assert.Empty(await ListAsync(w.Mohamed, options));
        Guid eye = Id(ItemOf(section, w.Entries.Eye));
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(eye, rating: 6)]));

        JsonElement removed = await ReadAsync(TryRemoveItemAsync(w.Mohamed, Id(section), eye));

        Assert.NotEqual(Version(section), Version(removed));
        Assert.DoesNotContain(ItemsOf(removed), i => i.GetProperty("skillItemId").GetGuid() == w.Entries.Eye);
        await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.sections.item_not_on_section", TryRemoveItemAsync(w.Mohamed, Id(section), eye));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.item_not_on_section", TrySaveAsync(w.Mohamed, Id(section), [Answer(eye, rating: 6)]));
        JsonElement option = Assert.Single(await ListAsync(w.Mohamed, options));
        Assert.Equal((w.Entries.Eye, "Rating", "TALK"),
            (option.GetProperty("skillItemId").GetGuid(), Text(option, "type"), Text(option.GetProperty("skillArea"), "code")));

        foreach (Guid other in new[] { w.Entries.Hidden, w.Entries.Focus, Guid.CreateVersion7() })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.item_not_offered", TryAddItemsAsync(w.Mohamed, Id(section), w.Entries.Eye, other));
        }

        await AssertRefusedAsync(HttpStatusCode.Conflict, "diagnosis.sections.item_already_on_section",
            TryAddItemsAsync(w.Mohamed, Id(section), w.Entries.Eye, w.Entries.Words));
        await AssertInvalidAsync(TryAddItemsAsync(w.Mohamed, Id(section)), "skillItemIds");

        // It comes back as a new item, without its old answer.
        JsonElement back = ItemOf(await ReadAsync(TryAddItemsAsync(w.Mohamed, Id(section), w.Entries.Eye)), w.Entries.Eye);
        Assert.NotEqual(eye, Id(back));
        Assert.True(IsNull(back, "rating"));

        JsonElement[] first = await AuditAsync(w.Ahmed, "SectionSkillItem", eye);
        Assert.Equal(["Create huda@masara.test", $"Update {ApiFactory.Mohamed}", $"Update {ApiFactory.Mohamed}"],
            first.Select(e => $"{Text(e, "action")} {Text(e, "userEmail")}").Order(StringComparer.Ordinal));
        JsonElement removal = Assert.Single(first, e => Text(e, "action") == "Update" && e.GetProperty("newValues").TryGetProperty("RemovedBy", out _));
        Assert.Equal(w.MohamedId, removal.GetProperty("newValues").GetProperty("RemovedBy").GetGuid());
        JsonElement again = Assert.Single(await AuditAsync(w.Ahmed, "SectionSkillItem", Id(back)));
        Assert.Equal(("Create", w.MohamedId), (Text(again, "action"), again.GetProperty("newValues").GetProperty("AddedBy").GetGuid()));
    }

    [Fact]
    public async Task TheAuditLog_SaysThatSomethingChanged_AndNotWhatItSays()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        (Guid eye, Guid words) = (Id(ItemOf(section, w.Entries.Eye)), Id(ItemOf(section, w.Entries.Words)));
        await ReadAsync(TryOutsideReportAsync(w.Huda, Id(section), "SECRET-CENTRE", Pdf, "SECRET-FILE.pdf"));
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(eye, rating: 7, note: "SECRET-ANSWER"), Answer(words, value: 987654)],
            [Tool(w.Entries.Articulation, "2026-10-01", ("SECRET-SCORE", "SECRET-RESULT"))], "SECRET-SEEN", "SECRET-STRONG", "SECRET-NEED", "SECRET-NOTE"));
        await ReadAsync(TrySignAsync(w.Mohamed, Id(section)));
        await ReadAsync(TryReturnAsync(w.Huda, Id(section), "SECRET-RETURN"));
        await ReadAsync(TryCancelAsync(w.Huda, w.Diagnosis, "SECRET-CANCEL"));
        string key = await Factory.ScalarAsync<string>("select \"StorageKey\" from diagnosis.outside_reports");

        List<JsonElement> entries = [];
        foreach (string entity in new[] { "DiagnosisSection", "SectionSkillItem", "ToolResult", "OutsideReport", "EducationalDiagnosis" })
        {
            JsonElement[] of = await AuditAsync(w.Ahmed, entity);
            Assert.NotEmpty(of);
            entries.AddRange(of);
        }

        string everything = string.Concat(entries.Select(e => e.GetRawText()));
        Assert.All(["SECRET", key, "987654"], told => Assert.DoesNotContain(told, everything, StringComparison.Ordinal));
        JsonElement answered = Assert.Single(await AuditAsync(w.Ahmed, "SectionSkillItem", eye), e => Text(e, "action") == "Update");
        Assert.Equal((ApiFactory.Mohamed, "***"), (Text(answered, "userEmail"), Text(answered.GetProperty("newValues"), "Rating")));
        JsonElement signed = Assert.Single(await AuditAsync(w.Ahmed, "DiagnosisSection", Id(section)),
            e => Text(e, "action") == "Update" && Text(e, "userEmail") == ApiFactory.Mohamed && e.GetProperty("newValues").TryGetProperty("SignedBy", out _));
        Assert.Equal(w.MohamedId, signed.GetProperty("newValues").GetProperty("SignedBy").GetGuid());
    }

    [Fact]
    public async Task ASupervisor_CompletesASectionFromAnOutsideReport()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        Assert.Equal((true, false, true), (Is(section, "canCompleteFromOutsideReport"), Is(section, "canOpenOutsideReport"), IsNull(section, "outsideReport")));
        foreach (string? none in new[] { null, "  " })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.outside_centre_required", TryOutsideReportAsync(w.Huda, Id(section), none, Pdf));
        }

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.outside_report_required", TryOutsideReportAsync(w.Huda, Id(section), Centre, null));
        await AssertInvalidAsync(TryOutsideReportAsync(w.Huda, Id(section), new string('م', 201), Pdf), "centreName");
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.consent.file_type", TryOutsideReportAsync(w.Huda, Id(section), Centre, "plain text"u8.ToArray()));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.consent.file_type", TryOutsideReportAsync(w.Huda, Id(section), Centre, []));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.consent.file_too_large",
            TryOutsideReportAsync(w.Huda, Id(section), Centre, [.. Pdf, .. new byte[10 * 1024 * 1024]]));

        JsonElement saved = await ReadAsync(TryOutsideReportAsync(w.Huda, Id(section), $" {Centre} ", Pdf, "../centre.pdf", Version(section)));

        Assert.NotEqual(Version(section), Version(saved));
        JsonElement report = saved.GetProperty("outsideReport");
        Assert.Equal((Centre, "centre.pdf", "application/pdf", (long)Pdf.Length),
            (Text(report, "centreName"), Text(report, "fileName"), Text(report, "contentType"), report.GetProperty("sizeBytes").GetInt64()));
        Assert.Equal(await Factory.UserIdAsync("huda@masara.test"), Id(report.GetProperty("addedBy")));
        AssertNow(report, "addedAt");
        Assert.True(Is(Assert.Single(SectionsOf(await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis)))), "isFromOutsideReport"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryOutsideReportAsync(w.Huda, Id(section), Centre, Pdf, version: Version(section)));

        // Without a file the one it has stays; with one it is replaced, and the old one is kept as history.
        JsonElement renamed = (await ReadAsync(TryOutsideReportAsync(w.Huda, Id(section), "مركز آخر", null))).GetProperty("outsideReport");
        Assert.Equal(("مركز آخر", "centre.pdf"), (Text(renamed, "centreName"), Text(renamed, "fileName")));
        byte[] second = [.. Pdf, 1, 2, 3];
        JsonElement replaced = (await ReadAsync(TryOutsideReportAsync(w.Huda, Id(section), Centre, second, "second.pdf"))).GetProperty("outsideReport");
        Assert.Equal("second.pdf", Text(replaced, "fileName"));
        HttpResponseMessage opened = await OpenOutsideReportAsync(w.Huda, Id(section));
        Assert.Equal(second, await opened.Content.ReadAsByteArrayAsync());
        Assert.Equal(2, await Factory.ScalarAsync<long>("select count(*) from diagnosis.outside_reports"));

        // It is filled and signed like any other.
        Assert.Equal("Signed", Text(await ReadAsync(TrySignAsync(w.Huda, Id(section))), "state"));
    }

    [Fact]
    public async Task TheOutsideReport_IsOpenedByWhoOpensTheMedicalFilesOrFillsTheSection_AndEachOpeningIsLogged()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient manager = await StaffAsync(w.Ahmed, "sara", BranchManager, Riyadh);
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);
        using HttpClient teacher = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        Guid teacherId = await Factory.UserIdAsync("rami@masara.test");
        Guid section = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, teacherId));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFoundCode, OpenOutsideReportAsync(w.Huda, section));
        await ReadAsync(TryOutsideReportAsync(w.Huda, section, Centre, Pdf));

        foreach (HttpClient reader in new[] { w.Huda, w.Layla, w.Ahmed, manager, teacher })
        {
            JsonElement read = await GetAsync(reader, SectionUrl(section));
            Assert.True(Is(read, "canOpenOutsideReport"));
            Assert.Equal((Centre, "centre.pdf", (long?)Pdf.Length), ReportOf(read));
            HttpResponseMessage opened = await OpenOutsideReportAsync(reader, section);
            Assert.Equal((HttpStatusCode.OK, "application/pdf"), (opened.StatusCode, opened.Content.Headers.ContentType!.MediaType));
            Assert.True(opened.Headers.CacheControl is { Private: true, NoCache: true });
            Assert.Equal("nosniff", Assert.Single(opened.Headers.GetValues("X-Content-Type-Options")));
        }

        Assert.Equal(5, await Factory.ScalarAsync<long>("select count(*) from diagnosis.outside_report_openings"));
        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from diagnosis.outside_report_openings where \"OpenedBy\" = @id", ("id", teacherId)));

        // Someone who reads the section without the medical files, and someone who reads nothing of the student. The first sees
        // that there is a report and of which centre, and nothing of its file.
        await ReadAsync(TryAssignAsync(w.Huda, section, null));
        foreach (HttpClient reader in new[] { coordinator, teacher })
        {
            JsonElement read = await GetAsync(reader, SectionUrl(section));
            Assert.False(Is(read, "canOpenOutsideReport"));
            Assert.Equal((Centre, null, null), ReportOf(read));
        }

        foreach (HttpClient other in new[] { coordinator, teacher, w.Omar, w.Mohamed })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFoundCode, OpenOutsideReportAsync(other, section));
        }

        Assert.Equal(5, await Factory.ScalarAsync<long>("select count(*) from diagnosis.outside_report_openings"));
    }

    [Fact]
    public async Task WhoOpenedTheOutsideReports_IsForTheSupervisors_AlsoOfTheOnesThatWereReplaced()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient manager = await StaffAsync(w.Ahmed, "sara", BranchManager, Riyadh);
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);
        Guid section = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId));
        Guid other = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology, w.MohamedId));
        Assert.Empty(await ListAsync(w.Huda, OpeningsOf(section)));

        foreach (Guid of in new[] { section, other })
        {
            await ReadAsync(TryOutsideReportAsync(w.Huda, of, Centre, Pdf));
        }

        Assert.Empty(await ListAsync(w.Huda, OpeningsOf(section)));
        await OpenOutsideReportAsync(w.Huda, section);
        await OpenOutsideReportAsync(w.Mohamed, section);
        await OpenOutsideReportAsync(manager, other);
        await ReadAsync(TryOutsideReportAsync(w.Huda, section, Centre, Pdf, "second.pdf"));
        await OpenOutsideReportAsync(w.Layla, section);

        foreach (HttpClient supervisor in new[] { w.Huda, w.Layla })
        {
            JsonElement[] openings = await ListAsync(supervisor, OpeningsOf(section));
            Assert.Equal([await Factory.UserIdAsync("layla@masara.test"), w.MohamedId, await HudaIdAsync()], openings.Select(o => Id(o.GetProperty("openedBy"))));
            Assert.All(openings, o => Assert.Equal(["openedAt", "openedBy"], o.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)));
            Assert.All(openings, o => AssertNow(o, "openedAt"));
        }

        // Also for those who may open the report there is no such log.
        foreach (HttpClient reader in new[] { manager, w.Ahmed, w.Mohamed, coordinator, w.Omar })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFoundCode, reader.GetAsync(TestApi.Url(OpeningsOf(section))));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFoundCode, w.Huda.GetAsync(TestApi.Url(OpeningsOf(Guid.CreateVersion7()))));
    }

    [Fact]
    public async Task ASectionCompletedFromAnOutsideReport_HoldsAToolResult()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid section = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech));
        await ReadAsync(TryOutsideReportAsync(w.Huda, section, Centre, Pdf));

        await ReadAsync(TrySaveAsync(w.Huda, section, tools: [Tool(w.Entries.Articulation, "2026-10-01", ("Total", "12"))]));
        await ReadAsync(TrySignAsync(w.Huda, section));

        JsonElement signed = await GetAsync(w.Huda, SectionUrl(section));
        Assert.Equal(("Signed", Centre), (Text(signed, "state"), Text(signed.GetProperty("outsideReport"), "centreName")));
        JsonElement result = Assert.Single(signed.GetProperty("tools").EnumerateArray());
        JsonElement score = Assert.Single(result.GetProperty("scores").EnumerateArray());
        Assert.Equal(("ARTIC", "2026-10-01", "Total", "12"),
            (Text(result.GetProperty("tool"), "code"), Text(result, "appliedOn"), Text(score, "name"), Text(score, "value")));
    }

    private static string OpeningsOf(Guid section) => $"{SectionUrl(section)}/outside-report/openings";

    private static (string? Centre, string? FileName, long? SizeBytes) ReportOf(JsonElement section)
    {
        JsonElement report = section.GetProperty("outsideReport");
        return (Text(report, "centreName"), Text(report, "fileName"), IsNull(report, "sizeBytes") ? null : report.GetProperty("sizeBytes").GetInt64());
    }

    private static Task<HttpResponseMessage> OpenOutsideReportAsync(HttpClient client, Guid section) =>
        client.GetAsync(TestApi.Url($"{SectionUrl(section)}/outside-report/file"));
}
