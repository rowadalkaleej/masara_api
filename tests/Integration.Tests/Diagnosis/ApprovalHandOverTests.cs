using System.Net;
using System.Text.Json;
using global::Diagnosis.Contracts.EducationalDiagnoses;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 75: what an approval gives to the other modules, to the student's page and to the catalog.</summary>
public sealed class ApprovalHandOverTests(ApiFactory factory) : ApprovalTestBase(factory)
{
    [Fact]
    public async Task AnEligibleApproval_HandsOverTheWholeDiagnosis_WithoutItsNotes()
    {
        using SectionWorld w = await SectionWorldAsync();
        Submitted s = await SubmitAsync(w);
        Assert.Empty(await ApprovedAsync(w.Diagnosis));

        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental,
            [Propose(s.Name, "AddToIep", 4, "SECRET-NOTE"), Propose(s.Eye, "AddToIep", 7, "SECRET-INTERNAL", isNoteInternal: true), Propose(s.Words, "NoAction")],
            "Eligible", "Moderate", "SECRET-RECOMMENDATIONS")));

        JsonElement approvedEvent = Assert.Single(await ApprovalEventsAsync());
        Assert.Equal((w.Diagnosis, w.Student, "FirstDiagnosis", "Eligible"), (approvedEvent.GetProperty("educationalDiagnosisId").GetGuid(),
            approvedEvent.GetProperty("studentId").GetGuid(), Text(approvedEvent, "purpose"), Text(approvedEvent, "outcome")));
        AssertNow(approvedEvent, "occurredAtUtc");

        // Ids, the purpose and the outcome, and no text of the diagnosis.
        Assert.Equal(["approvedBy", "educationalDiagnosisId", "eventId", "occurredAtUtc", "outcome", "purpose", "studentId"],
            approvedEvent.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

        ApprovedDiagnosis approved = Assert.Single(await ApprovedAsync(w.Diagnosis, Guid.CreateVersion7()));
        Assert.Equal((w.Diagnosis, w.Student, "FirstDiagnosis", "Eligible", "DEV", "Moderate"),
            (approved.Id, approved.StudentId, approved.Purpose, approved.Outcome, approved.Category.Code, approved.Degree));
        JsonElement result = (await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis))).GetProperty("result");
        Assert.Equal(result.GetProperty("approvedAt").GetDateTimeOffset(), approved.ApprovedAt);
        ApprovedSection section = Assert.Single(approved.Sections);
        Assert.Equal((s.Section, "SPEECH", w.MohamedId, "يحب الموسيقى.", "جلسات نطق."),
            (section.Id, section.Discipline.Code, section.AuthorId, section.Strengths, section.Needs));

        DateTimeOffset signedAt = (await GetAsync(w.Huda, SectionUrl(s.Section))).GetProperty("signedAt").GetDateTimeOffset();
        var items = section.Items.ToDictionary(i => i.SkillItemId);
        Assert.Equal(3, items.Count);
        ApprovedItem eye = items[w.Entries.Eye];
        Assert.Equal(("Rating", "TALK", 6, signedAt, true, false, "AddToIep", 7),
            (eye.Type, eye.SkillArea.Code, eye.Rating, eye.ScoredAt, eye.IsWeakPoint, eye.IsStrength, eye.Decision, eye.Priority));
        ApprovedItem words = items[w.Entries.Words];
        Assert.Equal((19m, 20m, "words", "HigherIsBetter", "NoAction", null),
            (words.Value, words.Target, words.Unit?.En, words.Direction, words.Decision, words.Priority));
        ApprovedItem name = items[w.Entries.Name];
        Assert.Equal(("No", true, "AddToIep", 4), (name.Answer, name.IsWeakPoint, name.Decision, name.Priority));
        Assert.DoesNotContain("SECRET", JsonSerializer.Serialize(approved), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheHandedOverItems_TellStrengthsFromItemsWithoutAScore()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech);
        (Guid eye, Guid name) = (Id(ItemOf(section, w.Entries.Eye)), Id(ItemOf(section, w.Entries.Name)));
        await ReadAsync(TrySaveAsync(w.Huda, Id(section), [Answer(eye, rating: 9), YesNo(name, "NotAssessed", "لم يتعاون.")]));
        await ReadAsync(TrySignAsync(w.Huda, Id(section)));
        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, [])));

        var items = Assert.Single(Assert.Single(await ApprovedAsync(w.Diagnosis)).Sections).Items.ToDictionary(i => i.SkillItemId);

        Assert.Equal((false, true, null), (items[w.Entries.Eye].IsWeakPoint, items[w.Entries.Eye].IsStrength, items[w.Entries.Eye].Decision));
        Assert.NotNull(items[w.Entries.Eye].ScoredAt);
        Assert.Equal(("NotAssessed", false, false, null), (items[w.Entries.Name].Answer, items[w.Entries.Name].IsWeakPoint, items[w.Entries.Name].IsStrength, items[w.Entries.Name].ScoredAt));
        Assert.Equal((null, false, false, null), (items[w.Entries.Words].Value, items[w.Entries.Words].IsWeakPoint, items[w.Entries.Words].IsStrength, items[w.Entries.Words].ScoredAt));
    }

    [Theory]
    [InlineData("NotEligible")]
    [InlineData("UnderObservation")]
    public async Task TheEventOfAnotherOutcome_SaysSo(string outcome)
    {
        using SectionWorld w = await SectionWorldAsync();
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental, outcome);

        Assert.Equal(outcome, Text(Assert.Single(await ApprovalEventsAsync()), "outcome"));
        Assert.Equal(outcome, Assert.Single(await ApprovedAsync(w.Diagnosis)).Outcome);
    }

    [Fact]
    public async Task TheCurrentCategoryAndDegree_AreThoseOfTheLatestApprovedDiagnosis_NeverOfAMedicalOne()
    {
        using SectionWorld w = await SectionWorldAsync();

        // Autism is on file with its category, and nothing is approved.
        Assert.Single(Records(await PageAsync(w.Huda, w.Student)));
        Assert.True(IsNull(await PageAsync(w.Huda, w.Student), "current"));

        await ApproveAsync(await SubmitAsync(w), degree: "Severe");
        JsonElement current = (await PageAsync(w.Mohamed, w.Student)).GetProperty("current");
        Assert.Equal(("DEV", "Severe", w.Diagnosis),
            (Text(current.GetProperty("category"), "code"), Text(current, "degree"), current.GetProperty("educationalDiagnosisId").GetGuid()));
        AssertNow(current, "approvedAt");

        // A diagnosis in progress or cancelled changes nothing, and neither does a new medical diagnosis.
        Guid cancelled = await StartAsync(w.Huda, w.Student);
        await ReadAsync(TryCancelAsync(w.Huda, cancelled));
        await AddAsync(w.Huda, w.Student, new { diagnosisId = w.World.Catalog.HearingLoss });
        Guid next = await StartAsync(w.Huda, w.Student);
        Assert.Equal(w.Diagnosis, (await PageAsync(w.Huda, w.Student)).GetProperty("current").GetProperty("educationalDiagnosisId").GetGuid());

        await ApproveAgainAsync(w.Huda, next, w.World.Catalog.Sensory, "NotEligible");
        current = (await PageAsync(w.Huda, w.Student)).GetProperty("current");
        Assert.Equal(("SENS", next, true), (Text(current.GetProperty("category"), "code"), current.GetProperty("educationalDiagnosisId").GetGuid(), IsNull(current, "degree")));
    }

    [Fact]
    public async Task TheApprovedCategory_CountsForTheOffer_NextToTheCurrentMedicalDiagnoses()
    {
        using SectionWorld w = await SectionWorldAsync();
        string sensory = $"{Catalog}/medical-categories/{w.World.Catalog.Sensory}/links";
        await SendAsync(w.Layla, HttpMethod.Put, $"{sensory}/{w.Entries.Vision}", null, HttpStatusCode.OK);
        await SendAsync(w.Layla, HttpMethod.Put, $"{sensory}/{w.Entries.Hidden}", null, HttpStatusCode.OK);
        Assert.Equal(["PSYCH", "SPEECH"], await OfferedAsync(w, w.Diagnosis));

        // Not while the diagnosis is only Submitted: the category is recorded with the approval.
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Sensory);

        // The section of Psychology came along from it, so that discipline is not offered again.
        Guid next = await StartAsync(w.Huda, w.Student);
        Assert.Equal(["SPEECH", "VISION"], await OfferedAsync(w, next));
        JsonElement vision = Assert.Single(await ListAsync(w.Huda, $"{DiagnosisUrl(next)}/section-options"), o => Text(o.GetProperty("discipline"), "code") == "VISION");
        Assert.True(Is(vision, "isSuggested"));
        JsonElement speech = await PickAsync(w.Huda, next, w.Entries.Speech);
        Assert.Contains(ItemsOf(speech), i => i.GetProperty("skillItemId").GetGuid() == w.Entries.Hidden);

        // Another student is offered no more than before.
        Guid others = await StartAsync(w.Huda, await RegisterAsync(w.Ahmed, Riyadh, "1800000033"));
        Assert.Equal(["PSYCH"], await OfferedAsync(w, others));

        // Only the latest approved diagnosis counts. The sections of both other disciplines come along.
        Assert.Equal(["VISION"], await OfferedAsync(w, next));
        await ApproveAgainAsync(w.Huda, next, w.World.Catalog.Developmental);
        Assert.Empty(await OfferedAsync(w, await StartAsync(w.Huda, w.Student)));
    }

    [Fact]
    public async Task TheApprovedCategory_CountsForTheRequiredSpecializations_AlsoWithoutAMedicalDiagnosis()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient manager = await StaffAsync(w.Ahmed, "sara", BranchManager, Riyadh);
        Guid audiology = Id(await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/specializations", new { code = "AUDIO", nameAr = "سمعيات", nameEn = "Audiology" }, HttpStatusCode.Created));
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/medical-categories/{w.World.Catalog.Sensory}/links/{audiology}", null, HttpStatusCode.OK);
        Guid student = await RegisterAsync(w.Ahmed, Riyadh, "1800000034");
        Guid diagnosis = await StartAsync(w.Huda, student);
        Assert.Empty(await RequiredAsync(w, student));
        Assert.Empty(await UncoveredAsync(manager));

        await ApproveEmptyAsync(w, diagnosis, w.World.Catalog.Sensory);

        Assert.Equal(["AUDIO"], await RequiredAsync(w, student));
        Assert.Equal([student], await UncoveredAsync(manager));
        Assert.Empty(await RequiredAsync(w, w.Student));
    }

    [Fact]
    public async Task TheCategoryOfAnApprovedDiagnosis_IsInUse_AndKeepsTheNamesItWasApprovedWith()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid category = Id(await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/medical-categories", new { code = "LEARN", nameAr = "صعوبات التعلم", nameEn = "Learning difficulties" }, HttpStatusCode.Created));
        string url = $"{Catalog}/medical-categories/{category}";
        await ApproveEmptyAsync(w, w.Diagnosis, category);

        await SendAsync(w.Layla, HttpMethod.Put, url, new { code = "LEARN", nameAr = "اسم جديد", nameEn = "New name" }, HttpStatusCode.OK);

        Assert.Equal("Learning difficulties", Text((await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis))).GetProperty("result").GetProperty("category"), "nameEn"));
        JsonElement refused = await SendAsync(w.Layla, HttpMethod.Delete, url, null, HttpStatusCode.Conflict);
        JsonElement usage = Assert.Single(refused.GetProperty("usage").EnumerateArray());
        Assert.Equal(("diagnosis.educational_diagnoses", 1), (Text(usage, "kind"), usage.GetProperty("count").GetInt32()));
    }

    [Fact]
    public async Task TheLatestDiagnosis_IsTheOneApprovedLast_AndSaysWhetherAnotherIsOpen()
    {
        using SectionWorld w = await SectionWorldAsync();
        Assert.Empty(await LatestAsync(w.Student));
        await ApproveAsync(await SubmitAsync(w));
        Assert.Equal(new LatestDiagnosis(w.Student, w.Diagnosis, "Eligible", IsAnotherOpen: false), Assert.Single(await LatestAsync(w.Student)));

        Guid again = await StartAsync(w.Huda, w.Student);
        Assert.Equal(new LatestDiagnosis(w.Student, w.Diagnosis, "Eligible", IsAnotherOpen: true), Assert.Single(await LatestAsync(w.Student, Guid.CreateVersion7())));

        await ApproveAgainAsync(w.Huda, again, w.World.Catalog.Developmental, "NotEligible");
        Assert.Equal(new LatestDiagnosis(w.Student, again, "NotEligible", IsAnotherOpen: false), Assert.Single(await LatestAsync(w.Student)));
    }

    private async Task<IReadOnlyList<LatestDiagnosis>> LatestAsync(params Guid[] students)
    {
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IApprovedDiagnosisDirectory>().GetLatestAsync(students);
    }

    private async Task<IReadOnlyList<ApprovedDiagnosis>> ApprovedAsync(params Guid[] ids)
    {
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IApprovedDiagnosisDirectory>().GetAsync(ids);
    }

    private async Task<JsonElement[]> ApprovalEventsAsync() =>
        [.. JsonElement.Parse(await Factory.ScalarAsync<string>(
            "select coalesce(json_agg(content::json), '[]')::text from shared.outbox_messages where type like '%EducationalDiagnosisApproved%'")).EnumerateArray()];

    private static async Task<string[]> OfferedAsync(SectionWorld w, Guid diagnosis) =>
        [.. (await ListAsync(w.Huda, $"{DiagnosisUrl(diagnosis)}/section-options")).Select(o => Text(o.GetProperty("discipline"), "code")!).Order(StringComparer.Ordinal)];

    private static async Task<string[]> RequiredAsync(SectionWorld w, Guid student) =>
        [.. (await GetAsync(w.Huda, TeamOf(student))).GetProperty("requiredSpecializations").EnumerateArray().Select(r => Text(r.GetProperty("specialization"), "code")!)];

    private static async Task<Guid[]> UncoveredAsync(HttpClient manager) =>
        [.. (await ListAsync(manager, $"{Diagnosis}/care-team/uncovered")).Select(u => Id(u.GetProperty("student")))];
}
