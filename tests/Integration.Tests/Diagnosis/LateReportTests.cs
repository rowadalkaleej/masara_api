using System.Net;
using System.Text.Json;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 77: a medical diagnosis that is added after the educational diagnosis started, or after it was
/// approved. Hearing loss is linked to the discipline VISION with its item SEE, and to EYE and HIDDEN of Speech.</summary>
public sealed class LateReportTests(ApiFactory factory) : ReDiagnosisTestBase(factory)
{
    private const string ItemsPermission = "diagnosis.sections.items_permission";
    private const string AddedKey = "diagnosis.medical_diagnosis_added";

    [Fact]
    public async Task WhileADiagnosisIsOpen_ASupervisorSeesWhatALateMedicalDiagnosisLinks_AndChooses()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid see = await LinkHearingLossAsync(w);
        JsonElement speech = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        Assert.True(IsNull(await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis)), "newlyLinked"));

        JsonElement record = await AddAsync(w.Mohamed, w.Student, new { diagnosisId = w.World.Catalog.HearingLoss });

        JsonElement diagnosis = await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis));
        JsonElement linked = diagnosis.GetProperty("newlyLinked");
        JsonElement medical = Assert.Single(linked.GetProperty("medicalDiagnoses").EnumerateArray());
        Assert.Equal((Id(record), w.World.Catalog.HearingLoss, "Hearing loss"),
            (Id(medical), Id(medical.GetProperty("diagnosis")), Text(medical.GetProperty("diagnosis"), "nameEn")));
        AssertNow(medical, "enteredAt");
        Assert.Equal([(w.Entries.Vision, "VISION")], linked.GetProperty("disciplines").EnumerateArray().Select(d => (Id(d), Text(d, "code")!)));
        JsonElement section = Assert.Single(linked.GetProperty("sections").EnumerateArray());
        Assert.Equal((Id(speech), w.Entries.Speech, "Open"),
            (section.GetProperty("sectionId").GetGuid(), Id(section.GetProperty("discipline")), Text(section, "state")));

        // EYE is linked too, and is on the section.
        JsonElement item = Assert.Single(section.GetProperty("items").EnumerateArray());
        Assert.Equal((w.Entries.Hidden, "مدخل HIDDEN", "Entry HIDDEN", "Rating", "TALK"),
            (item.GetProperty("skillItemId").GetGuid(), Text(item, "nameAr"), Text(item, "nameEn"), Text(item, "type"), Text(item.GetProperty("skillArea"), "code")));

        // Nothing was added by itself, and only the Supervisors choose.
        Assert.Single(SectionsOf(diagnosis));
        Assert.Equal(3, ItemsOf(await GetAsync(w.Huda, SectionUrl(Id(speech)))).Length);
        Assert.False(IsNull(await GetAsync(w.Layla, DiagnosisUrl(w.Diagnosis)), "newlyLinked"));
        Assert.True(IsNull(await GetAsync(w.Mohamed, DiagnosisUrl(w.Diagnosis)), "newlyLinked"));

        JsonElement vision = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Vision);
        Assert.Equal([see], ItemsOf(vision).Select(i => i.GetProperty("skillItemId").GetGuid()));
        linked = (await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis))).GetProperty("newlyLinked");
        Assert.Empty(linked.GetProperty("disciplines").EnumerateArray());
        Assert.Equal([Id(speech)], linked.GetProperty("sections").EnumerateArray().Select(s => s.GetProperty("sectionId").GetGuid()));

        // Huda has no permission to edit the items, and needs none for these.
        speech = await ReadAsync(TryAddItemsAsync(w.Huda, Id(speech), w.Entries.Hidden));
        Assert.False(Is(speech, "canEditItems"));
        Assert.True(IsNull(ItemOf(speech, w.Entries.Hidden), "rating"));
        Assert.True(IsNull(await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis)), "newlyLinked"));
        JsonElement added = Assert.Single(await AuditAsync(w.Ahmed, "SectionSkillItem", Id(ItemOf(speech, w.Entries.Hidden))));
        Assert.Equal(("Create", "huda@masara.test"), (Text(added, "action"), Text(added, "userEmail")));
    }

    [Fact]
    public async Task WithoutThePermission_ASupervisorAddsOnlyItemsThatAreNewlyLinked_AndNobodyElseAddsThem()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient manager = await StaffAsync(w.Ahmed, "sara", BranchManager, Riyadh);
        await LinkHearingLossAsync(w);
        Guid speech = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId));
        Guid later = await AddItemAsync(w, "LATER", w.Entries.Speech);
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/standard-set/{later}", null, HttpStatusCode.NoContent);
        await AssertRefusedAsync(HttpStatusCode.Forbidden, ItemsPermission, TryAddItemsAsync(w.Huda, speech, w.Entries.Hidden));
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.World.Catalog.HearingLoss });

        // The standard set offers LATER as well, and that is not what the report brought.
        await AssertRefusedAsync(HttpStatusCode.Forbidden, ItemsPermission, TryAddItemsAsync(w.Huda, speech, later));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, ItemsPermission, TryAddItemsAsync(w.Huda, speech, w.Entries.Hidden, later));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, ItemsPermission, TryAddItemsAsync(w.Mohamed, speech, w.Entries.Hidden));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, NotYours, TryAddItemsAsync(manager, speech, w.Entries.Hidden));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFoundCode, TryAddItemsAsync(w.Omar, speech, w.Entries.Hidden));
        await AssertInvalidAsync(TryAddItemsAsync(w.Huda, speech), "skillItemIds");

        // A diagnosis that no longer applies brings nothing.
        Assert.Equal(HttpStatusCode.OK, (await MarkAsync(w.Huda, record)).StatusCode);
        Assert.True(IsNull(await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis)), "newlyLinked"));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, ItemsPermission, TryAddItemsAsync(w.Huda, speech, w.Entries.Hidden));

        // With the permission it is as before.
        await GrantItemsEditAsync(w.Ahmed, await HudaIdAsync(), Riyadh);
        await ReadAsync(TryAddItemsAsync(w.Huda, speech, later));
    }

    [Fact]
    public async Task ASignedSection_TakesANewlyLinkedItem_OnceItIsReturned()
    {
        using SectionWorld w = await SectionWorldAsync();
        await LinkHearingLossAsync(w);
        Guid speech = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId));
        await ReadAsync(TrySignAsync(w.Mohamed, speech));
        await AddAsync(w.Mohamed, w.Student, new { diagnosisId = w.World.Catalog.HearingLoss });

        JsonElement submitted = await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis));
        Assert.Equal(("Submitted", "Signed"),
            (Text(submitted, "state"), Text(Assert.Single(submitted.GetProperty("newlyLinked").GetProperty("sections").EnumerateArray()), "state")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, IsSigned, TryAddItemsAsync(w.Huda, speech, w.Entries.Hidden));

        await ReadAsync(TryReturnAsync(w.Huda, speech));
        JsonElement returned = await ReadAsync(TryAddItemsAsync(w.Huda, speech, w.Entries.Hidden));
        Assert.Equal("Returned", Text(returned, "state"));
        await ReadAsync(TrySaveAsync(w.Mohamed, speech, [Answer(Id(ItemOf(returned, w.Entries.Hidden)), rating: 9)]));
        await ReadAsync(TrySignAsync(w.Mohamed, speech));
    }

    [Fact]
    public async Task AMedicalDiagnosisAfterTheApproval_LeavesTheDiagnosisAsItWas_AndTellsTheSupervisorsInTheApp()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await LinkHearingLossAsync(w);

        // Neither for a student without a diagnosis nor while one is open.
        await AddAsync(w.Huda, await RegisterAsync(w.Ahmed, Riyadh, "1800000051"), new { diagnosisId = w.World.Catalog.Adhd });
        Submitted s = await SubmitAsync(w);
        await AddAsync(w.Huda, w.Student, new { diagnosisId = w.World.Catalog.Adhd });
        await ApproveAsync(s);
        await DrainOutboxAsync();
        string approved = (await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis))).GetRawText();
        string section = (await GetAsync(w.Huda, SectionUrl(s.Section))).GetRawText();
        Factory.Console.Clear();

        await AddAsync(w.Mohamed, w.Student, new { diagnosisId = w.World.Catalog.HearingLoss, notes = "SECRET-NOTE" });
        await DrainOutboxAsync();

        Assert.Equal(approved, (await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis))).GetRawText());
        Assert.Equal(section, (await GetAsync(w.Huda, SectionUrl(s.Section))).GetRawText());
        foreach (HttpClient supervisor in new[] { w.Huda, reem })
        {
            JsonElement told = Assert.Single(await ToldAsync(supervisor, AddedKey));
            Assert.Equal($"/diagnosis/students/{w.Student}", Text(told, "link"));
            Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
            Assert.All(["Hearing", "HEARING", "السمع", "SECRET"], word => Assert.DoesNotContain(word, told.GetRawText(), StringComparison.Ordinal));
        }

        foreach (HttpClient other in new[] { w.Mohamed, w.Omar, w.Layla, w.Ahmed, guardian })
        {
            Assert.Empty(await ToldAsync(other, AddedKey));
        }

        Assert.DoesNotContain(Factory.Console.Lines, l => l.Contains("[notifications:console]", StringComparison.Ordinal));

        // Not the one who added it.
        await AddAsync(w.Huda, w.Student, new { diagnosisId = w.World.Catalog.Adhd });
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(w.Huda, AddedKey));
        Assert.Equal(2, (await ToldAsync(reem, AddedKey)).Length);

        // The report of a guardian tells it only when it brings a new diagnosis.
        await AcceptUploadAsync(new { kind = "Report", medicalDiagnosisId = Id(Records(await PageAsync(w.Huda, w.Student))[0]) });
        Assert.Equal(2, (await ToldAsync(reem, AddedKey)).Length);
        await AcceptUploadAsync(new { kind = "Report", newMedicalDiagnosis = new { diagnosisId = w.World.Catalog.Autism } });
        Assert.Equal(3, (await ToldAsync(reem, AddedKey)).Length);

        // From the start of a re-diagnosis the diagnosis itself shows it.
        await StartAgainAsync(w.Huda, w.Student);
        await AddAsync(w.Huda, w.Student, new { diagnosisId = w.World.Catalog.HearingLoss });
        await DrainOutboxAsync();
        Assert.Equal(3, (await ToldAsync(reem, AddedKey)).Length);

        async Task AcceptUploadAsync(object body)
        {
            HttpResponseMessage sent = await guardian.UploadAsync($"{Diagnosis}/my-children/{w.Student}/report-uploads", Pdf, "report.pdf");
            JsonElement upload = await ReadAsync(Task.FromResult(sent), HttpStatusCode.Created);
            await ReadAsync(SendVersionedAsync(w.Huda, HttpMethod.Post, $"{Diagnosis}/report-uploads/{Id(upload)}/accept", body, null));
            await DrainOutboxAsync();
        }
    }

    [Fact]
    public async Task AReDiagnosis_ShowsWhatCameAfterTheLastApproval_AndNotWhatWasThereBefore()
    {
        using SectionWorld w = await SectionWorldAsync();
        await LinkHearingLossAsync(w);
        Submitted s = await SubmitAsync(w);
        JsonElement before = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.World.Catalog.HearingLoss });
        await ApproveAsync(s);
        JsonElement after = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.World.Catalog.HearingLoss });
        Assert.NotEqual(Id(before), Id(after));

        JsonElement again = await StartAgainAsync(w.Huda, w.Student);

        JsonElement linked = again.GetProperty("newlyLinked");
        Assert.Equal([Id(after)], linked.GetProperty("medicalDiagnoses").EnumerateArray().Select(Id));
        Assert.Equal([w.Entries.Vision], linked.GetProperty("disciplines").EnumerateArray().Select(Id));
        JsonElement speech = await SectionOfAsync(w.Huda, again, w.Entries.Speech);
        Assert.Equal([Id(speech)], linked.GetProperty("sections").EnumerateArray().Select(l => l.GetProperty("sectionId").GetGuid()));

        // Added like any other late one, without the permission to edit the items.
        await ReadAsync(TryAddItemsAsync(w.Huda, Id(speech), w.Entries.Hidden));
        Assert.Empty((await GetAsync(w.Huda, DiagnosisUrl(Id(again)))).GetProperty("newlyLinked").GetProperty("sections").EnumerateArray());
    }

    /// <summary>What the class says of the catalog. Answers with SEE.</summary>
    private static async Task<Guid> LinkHearingLossAsync(SectionWorld w)
    {
        Guid see = await AddItemAsync(w, "SEE", w.Entries.Vision);
        foreach (Guid entry in new[] { w.Entries.Vision, see, w.Entries.Eye, w.Entries.Hidden })
        {
            await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/medical-diagnoses/{w.World.Catalog.HearingLoss}/links/{entry}", null, HttpStatusCode.OK);
        }

        return see;
    }

    private static async Task<Guid> AddItemAsync(SectionWorld w, string code, Guid discipline) =>
        Id(await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/skill-items",
            new { code, nameAr = $"مدخل {code}", nameEn = $"Entry {code}", parentId = w.Entries.SkillArea, attributes = new { type = "Rating", discipline } }, HttpStatusCode.Created));
}
