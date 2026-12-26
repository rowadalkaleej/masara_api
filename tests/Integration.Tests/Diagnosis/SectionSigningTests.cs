using System.Net;
using System.Text.Json;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 72: signing and returning a diagnosis section, what that does to the state of the educational
/// diagnosis, cancelling it, and who may do what.</summary>
public sealed class SectionSigningTests(ApiFactory factory) : SectionTestBase(factory)
{
    private const string NotSigned = "diagnosis.sections.not_signed";
    private const string AlreadyOpen = "diagnosis.educational_diagnoses.already_open";

    [Fact]
    public async Task SigningTheLastSection_SubmitsTheDiagnosis_AndPickingAnotherOneBringsItBack()
    {
        using SectionWorld w = await SectionWorldAsync();
        Assert.Equal(("InProgress", true), StateOf(await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis))));
        JsonElement speech = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        JsonElement psychology = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology);

        // Nothing is answered, and that stops nothing.
        JsonElement signed = await ReadAsync(TrySignAsync(w.Mohamed, Id(speech), Version(speech)));

        Assert.Equal(("Signed", w.MohamedId, false), (Text(signed, "state"), Id(signed.GetProperty("signedBy")), Is(signed, "canFill")));
        AssertNow(signed, "signedAt");
        Assert.Equal("InProgress", Text(signed, "diagnosisState"));
        Assert.Equal("Submitted", Text(await ReadAsync(TrySignAsync(w.Huda, Id(psychology))), "diagnosisState"));
        JsonElement submitted = await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis));
        Assert.Equal(("Submitted", true), StateOf(submitted));
        AssertNow(submitted, "submittedAt");
        Assert.Equal([w.MohamedId, await HudaIdAsync()], SectionsOf(submitted).Select(s => Id(s.GetProperty("signedBy"))));

        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/standard-set/{w.Entries.Vision}", null, HttpStatusCode.NoContent);
        JsonElement back = await ReadAsync(TryPickAsync(w.Huda, w.Diagnosis, w.Entries.Vision, null, Version(submitted)), HttpStatusCode.Created);
        Assert.Equal(("InProgress", true), StateOf(back));
        Assert.True(IsNull(back, "submittedAt"));

        // The Supervisor who picks, fills and signs never joins the care team.
        Assert.Equal([w.MohamedId], await MembersAsync(w.Huda, w.Student));
    }

    [Fact]
    public async Task ASignedSection_DoesNotChange_AndOnlyASignedOneIsReturned()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotSigned, TryReturnAsync(w.Huda, Id(section)));
        await GrantItemsEditAsync(w.Ahmed, w.MohamedId, Riyadh);
        await ReadAsync(TrySignAsync(w.Mohamed, Id(section)));

        foreach (Task<HttpResponseMessage> refused in new[]
        {
            TrySaveAsync(w.Mohamed, Id(section)), TrySignAsync(w.Mohamed, Id(section)), TryAssignAsync(w.Huda, Id(section), null),
            TryAddItemsAsync(w.Mohamed, Id(section), w.Entries.Eye), TryRemoveItemAsync(w.Mohamed, Id(section), Id(ItemOf(section, w.Entries.Eye))),
            TryOutsideReportAsync(w.Huda, Id(section), "مركز النور", Pdf),
        })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, IsSigned, refused);
        }

        JsonElement now = await GetAsync(w.Huda, SectionUrl(Id(section)));
        Assert.Equal((false, false, true, false, false),
            (Is(now, "canFill"), Is(now, "canEditItems"), Is(now, "canReturn"), Is(now, "canAssign"), Is(now, "canCompleteFromOutsideReport")));
    }

    [Fact]
    public async Task AReturnedSection_CarriesTheReason_AndIsFilledAndSignedAgain()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        JsonElement signed = await ReadAsync(TrySignAsync(w.Mohamed, Id(section)));
        Assert.Equal("Submitted", Text(signed, "diagnosisState"));

        foreach (string? none in new[] { null, "", "   " })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.return_reason_required", TryReturnAsync(w.Huda, Id(section), none));
        }

        await AssertInvalidAsync(TryReturnAsync(w.Huda, Id(section), new string('س', 1001)), "reason");
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryReturnAsync(w.Huda, Id(section), version: Version(section)));
        JsonElement returned = await ReadAsync(TryReturnAsync(w.Huda, Id(section), $"  {ReturnReason} ", Version(signed)));

        Assert.Equal(("Returned", ReturnReason, "InProgress"), (Text(returned, "state"), Text(returned, "returnReason"), Text(returned, "diagnosisState")));
        Assert.Equal(await HudaIdAsync(), Id(returned.GetProperty("returnedBy")));
        AssertNow(returned, "returnedAt");
        Assert.True(IsNull(returned, "signedBy") && IsNull(returned, "signedAt"));
        Assert.Equal(w.MohamedId, Id(returned.GetProperty("assignee")));
        JsonElement diagnosis = await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis));
        Assert.Equal(("InProgress", ReturnReason), (Text(diagnosis, "state"), Text(Assert.Single(SectionsOf(diagnosis)), "returnReason")));

        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), observations: "أكملت الملاحظات."));
        JsonElement again = await ReadAsync(TrySignAsync(w.Mohamed, Id(section)));
        Assert.Equal(("Signed", "Submitted"), (Text(again, "state"), Text(again, "diagnosisState")));
        Assert.All(["returnReason", "returnedBy", "returnedAt"], p => Assert.True(IsNull(again, p), p));
    }

    [Fact]
    public async Task TwoLastSections_SignedAtTheSameMoment_SubmitTheDiagnosis()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId));
        Guid psychology = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology));

        HttpResponseMessage[] answers = await SendTogetherAsync(w.Diagnosis, () => TrySignAsync(w.Mohamed, speech), () => TrySignAsync(w.Huda, psychology));

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        Assert.Equal("Submitted", Text(await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis)), "state"));
    }

    [Fact]
    public async Task ASectionPickedWhileTheLastOneIsSigned_NeverLeavesASubmittedDiagnosisWithAnUnsignedSection()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId));

        HttpResponseMessage[] answers = await SendTogetherAsync(
            w.Diagnosis, () => TrySignAsync(w.Mohamed, speech), () => TryPickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology, null));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Created], answers.Select(a => a.StatusCode));
        JsonElement diagnosis = await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis));
        Assert.Equal(["Signed", "Open"], SectionsOf(diagnosis).Select(s => Text(s, "state")));
        Assert.Equal("InProgress", Text(diagnosis, "state"));
        Assert.True(IsNull(diagnosis, "submittedAt"));
    }

    [Fact]
    public async Task ACancelledDiagnosis_StaysToRead_AndNothingInItChanges()
    {
        using SectionWorld w = await SectionWorldAsync();
        await GrantItemsEditAsync(w.Ahmed, w.MohamedId, Riyadh);
        JsonElement speech = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        Guid psychology = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology, w.MohamedId));
        await ReadAsync(TrySignAsync(w.Mohamed, psychology));
        await AssertInvalidAsync(TryCancelAsync(w.Huda, w.Diagnosis, new string('س', 1001)), "reason");
        uint before = Version(await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis)));

        JsonElement cancelled = await ReadAsync(TryCancelAsync(w.Huda, w.Diagnosis, " انتقل الطالب. ", before));

        Assert.Equal(("Cancelled", false), StateOf(cancelled));
        Assert.Equal(("انتقل الطالب.", await HudaIdAsync()), (Text(cancelled, "cancelReason"), Id(cancelled.GetProperty("cancelledBy"))));
        AssertNow(cancelled, "cancelledAt");
        Assert.All(SectionsOf(cancelled), s => Assert.Equal((false, false), (Is(s, "canFill"), Is(s, "needsReassign"))));
        Guid eye = Id(ItemOf(speech, w.Entries.Eye));
        foreach (Task<HttpResponseMessage> refused in new[]
        {
            TryCancelAsync(w.Huda, w.Diagnosis), TryPickAsync(w.Huda, w.Diagnosis, w.Entries.Vision, null), TryAssignAsync(w.Huda, Id(speech), null),
            TrySaveAsync(w.Mohamed, Id(speech)), TryAddItemsAsync(w.Mohamed, Id(speech), w.Entries.Eye), TryRemoveItemAsync(w.Mohamed, Id(speech), eye),
            TryOutsideReportAsync(w.Huda, Id(speech), "مركز النور", Pdf), TrySignAsync(w.Mohamed, Id(speech)), TryReturnAsync(w.Huda, psychology),
            TryConsentAsync(w.Huda, w.Diagnosis),
            SendVersionedAsync(w.Huda, HttpMethod.Put, $"{DiagnosisUrl(w.Diagnosis)}/tell-guardian", new { tellGuardian = true }, null),
        })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpen, refused);
        }

        JsonElement read = await GetAsync(w.Mohamed, SectionUrl(psychology));
        Assert.Equal(("Cancelled", "Signed", w.MohamedId), (Text(read, "diagnosisState"), Text(read, "state"), Id(read.GetProperty("signedBy"))));
        JsonElement forSupervisor = await GetAsync(w.Huda, SectionUrl(psychology));
        Assert.All(["canFill", "canEditItems", "canReturn", "canAssign", "canCompleteFromOutsideReport"], p => Assert.False(Is(forSupervisor, p), p));
    }

    [Fact]
    public async Task ASubmittedDiagnosis_StillBlocksANewOne_AndACancelledOneDoesNot()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid section = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId));
        await ReadAsync(TrySignAsync(w.Mohamed, section));
        Guid referral = Id(await SendAsync(w.Huda, HttpMethod.Post, $"{Diagnosis}/referrals", new { studentId = w.Student, report = "لا يتابع الدرس." }, HttpStatusCode.Created));
        Task<HttpResponseMessage> AcceptAsync() => SendVersionedAsync(w.Huda, HttpMethod.Post, $"{Diagnosis}/referrals/{referral}/accept", null, null);
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyOpen, AcceptAsync());

        // The reason is optional.
        JsonElement cancelled = await ReadAsync(TryCancelAsync(w.Huda, w.Diagnosis));

        Assert.True(IsNull(cancelled, "cancelReason"));
        Guid next = (await ReadAsync(AcceptAsync())).GetProperty("educationalDiagnosisId").GetGuid();
        Assert.NotEqual(w.Diagnosis, next);
        Assert.Empty(SectionsOf(await GetAsync(w.Huda, DiagnosisUrl(next))));
        await PickAsync(w.Huda, next, w.Entries.Speech, w.MohamedId);
    }

    [Fact]
    public async Task AReaderWhoMayNotChangeIt_IsRefusedWith403_AndTheSectionDoesNotExistForOthers()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech);
        Guid eye = Id(ItemOf(section, w.Entries.Eye));
        using HttpClient manager = await StaffAsync(w.Ahmed, "sara", BranchManager, Riyadh);
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);
        using HttpClient member = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        await SendAsync(w.Huda, HttpMethod.Post, TeamOf(w.Student), new { userId = await Factory.UserIdAsync("rami@masara.test") }, HttpStatusCode.Created);

        (string Code, Task<HttpResponseMessage> Request)[] Changes(HttpClient by) =>
        [
            (NotYours, TrySaveAsync(by, Id(section))), (NotYours, TrySignAsync(by, Id(section))), (NotYours, TryAddItemsAsync(by, Id(section), w.Entries.Eye)),
            (NotYours, TryRemoveItemAsync(by, Id(section), eye)), (SupervisorOnly, TryReturnAsync(by, Id(section))),
            (SupervisorOnly, TryAssignAsync(by, Id(section), null)), (SupervisorOnly, TryOutsideReportAsync(by, Id(section), "مركز النور", Pdf)),
            (SupervisorOnly, TryPickAsync(by, w.Diagnosis, w.Entries.Psychology, null)),
            ("diagnosis.educational_diagnoses.supervisor_only", TryCancelAsync(by, w.Diagnosis)),
            (SupervisorOnly, by.GetAsync(TestApi.Url($"{DiagnosisUrl(w.Diagnosis)}/section-options"))),
            (SupervisorOnly, by.GetAsync(TestApi.Url($"{DiagnosisUrl(w.Diagnosis)}/assignees"))),
        ];

        foreach (HttpClient reader in new[] { manager, coordinator, member, w.Ahmed })
        {
            JsonElement read = await GetAsync(reader, SectionUrl(Id(section)));
            Assert.All(["canFill", "canEditItems", "canReturn", "canAssign", "canCompleteFromOutsideReport"], p => Assert.False(Is(read, p), p));
            Assert.False(Is(await GetAsync(reader, DiagnosisUrl(w.Diagnosis)), "canEdit"));
            foreach ((string code, Task<HttpResponseMessage> request) in Changes(reader))
            {
                await AssertRefusedAsync(HttpStatusCode.Forbidden, code, request);
            }
        }

        // Omar supervises another branch, and Mohamed is not on the care team.
        foreach (HttpClient other in new[] { w.Omar, w.Mohamed })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFoundCode, other.GetAsync(TestApi.Url(SectionUrl(Id(section)))));
            foreach ((string _, Task<HttpResponseMessage> request) in Changes(other))
            {
                Assert.Equal(HttpStatusCode.NotFound, (await request).StatusCode);
            }
        }

        // The Head Supervisor acts on every student.
        Assert.Equal("Signed", Text(await ReadAsync(TrySignAsync(w.Layla, Id(section))), "state"));
    }

    [Fact]
    public async Task ASupervisor_FillsAndSignsASectionGivenToSomebodyElse_UnderTheirOwnName()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        Assert.True(Is(section, "canFill"));

        await ReadAsync(TrySaveAsync(w.Huda, Id(section), observations: "كتبتها المشرفة."));
        JsonElement signed = await ReadAsync(TrySignAsync(w.Huda, Id(section)));

        Assert.Equal((w.MohamedId, await HudaIdAsync()), (Id(signed.GetProperty("assignee")), Id(signed.GetProperty("signedBy"))));
        Assert.Equal([w.MohamedId], await MembersAsync(w.Huda, w.Student));
    }

    [Fact]
    public async Task TheHeadSupervisor_PicksGivesCompletesReturnsAndCancels()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid layla = await Factory.UserIdAsync("layla@masara.test");
        JsonElement section = await PickAsync(w.Layla, w.Diagnosis, w.Entries.Speech);
        Assert.All(["canFill", "canAssign", "canCompleteFromOutsideReport"], p => Assert.True(Is(section, p), p));

        Assert.Equal(w.MohamedId, Id((await ReadAsync(TryAssignAsync(w.Layla, Id(section), w.MohamedId))).GetProperty("assignee")));
        JsonElement completed = await ReadAsync(TryOutsideReportAsync(w.Layla, Id(section), "مركز النور", Pdf));
        Assert.Equal(layla, Id(completed.GetProperty("outsideReport").GetProperty("addedBy")));

        await ReadAsync(TrySignAsync(w.Mohamed, Id(section)));
        JsonElement returned = await ReadAsync(TryReturnAsync(w.Layla, Id(section)));
        Assert.Equal(("Returned", layla), (Text(returned, "state"), Id(returned.GetProperty("returnedBy"))));

        JsonElement cancelled = await ReadAsync(TryCancelAsync(w.Layla, w.Diagnosis));
        Assert.Equal(("Cancelled", layla), (Text(cancelled, "state"), Id(cancelled.GetProperty("cancelledBy"))));
    }

    [Fact]
    public async Task SomeoneTakenOffTheCareTeamAtTheSameMoment_ChangesNothingInTheSection()
    {
        using SectionWorld w = await SectionWorldAsync();
        await GrantItemsEditAsync(w.Ahmed, w.MohamedId, Riyadh);
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        Guid huda = await HudaIdAsync();
        Func<uint, Task<HttpResponseMessage>>[] changes =
        [
            version => TrySaveAsync(w.Mohamed, Id(section), observations: "نص", version: version),
            version => TrySignAsync(w.Mohamed, Id(section), version),
            _ => TryRemoveItemAsync(w.Mohamed, Id(section), Id(ItemOf(section, w.Entries.Eye))),
        ];

        foreach (Func<uint, Task<HttpResponseMessage>> change in changes)
        {
            uint version = Version(await GetAsync(w.Mohamed, SectionUrl(Id(section))));

            HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
                $"""
                {HoldTheDiagnosis};
                update diagnosis.student_care_team_members set "RemovedAt" = now(), "RemovedBy" = @by where "StudentId" = @student and "RemovedAt" is null
                """,
                [("diagnosis", w.Diagnosis), ("by", huda), ("student", w.Student)], () => change(version));

            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFoundCode, Task.FromResult(late));
            JsonElement still = await GetAsync(w.Huda, SectionUrl(Id(section)));
            Assert.Equal((version, "Open", 3), (Version(still), Text(still, "state"), ItemsOf(still).Length));

            // Back on the care team for the next one.
            await ReadAsync(TryAssignAsync(w.Huda, Id(section), w.MohamedId));
        }
    }

    [Fact]
    public async Task ASupervisorWhoseStudentMovesBranchAtTheSameMoment_PicksNoSection()
    {
        using SectionWorld w = await SectionWorldAsync();

        HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
            $"{HoldTheDiagnosis}; update students.students set \"BranchId\" = @jeddah where \"Id\" = @student",
            [("diagnosis", w.Diagnosis), ("jeddah", Jeddah), ("student", w.Student)], () => TryPickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, null));

        await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.educational_diagnoses.not_found", Task.FromResult(late));
        Assert.Empty(SectionsOf(await GetAsync(w.Omar, DiagnosisUrl(w.Diagnosis))));
    }

    [Fact]
    public async Task TakingAMemberOffTheCareTeam_WaitsForWhatTheyAreSigning_SoNothingIsLeftBehind()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid section = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId));

        HttpResponseMessage removed = await Factory.SendWhileAnotherCommitsAsync(
            $"{HoldTheDiagnosis}; update diagnosis.sections set \"State\" = 'Signed', \"SignedBy\" = @by, \"SignedAt\" = now() where \"Id\" = @section",
            [("diagnosis", w.Diagnosis), ("by", w.MohamedId), ("section", section)],
            () => SendVersionedAsync(w.Huda, HttpMethod.Post, $"{TeamOf(w.Student)}/{w.MohamedId}/remove", null, null));

        await ReadAsync(Task.FromResult(removed));
        Assert.Empty(await MembersAsync(w.Huda, w.Student));
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where type like '%SectionsLeftToReassign%'"));
    }

    /// <summary>The lock every change of the diagnosis and its sections takes.</summary>
    private const string HoldTheDiagnosis = "select 1 from diagnosis.educational_diagnoses where \"Id\" = @diagnosis for update";

    private static (string? State, bool CanEdit) StateOf(JsonElement diagnosis) => (Text(diagnosis, "state"), Is(diagnosis, "canEdit"));
}
