using System.Net;
using System.Text.Json;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 72: what each one has to fill, the sections whose assignee has gone, and who is told
/// what.</summary>
public sealed class SectionListTests(ApiFactory factory) : SectionTestBase(factory)
{
    private const string Mine = $"{Sections}/mine";
    private const string ToReassign = $"{Sections}/to-reassign";
    private const string AssignedKey = "diagnosis.section_to_fill";
    private const string ReturnedKey = "diagnosis.section_sent_back";
    private const string SubmittedKey = "diagnosis.educational_diagnosis_submitted";
    private const string LeftKey = "diagnosis.sections_to_reassign";
    private const string SignedAgainKey = "diagnosis.section_signed_again";
    private const string OrganizationAdministrator = "company_admin";

    [Fact]
    public async Task MySections_AreTheUnsignedOnesGivenToMe_TheReturnedFirstAndThenTheOldest()
    {
        using SectionWorld w = await SectionWorldAsync();
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/standard-set/{w.Entries.Vision}", null, HttpStatusCode.NoContent);
        JsonElement speech = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology);
        Guid vision = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Vision, w.MohamedId));
        Assert.Equal([("SPEECH", "Open"), ("VISION", "Open")], (await ListAsync(w.Mohamed, Mine)).Select(Row));

        await ReadAsync(TrySignAsync(w.Mohamed, vision));
        Assert.Equal([("SPEECH", "Open")], (await ListAsync(w.Mohamed, Mine)).Select(Row));
        await ReadAsync(TryReturnAsync(w.Huda, vision));
        JsonElement returned = await GetAsync(w.Mohamed, SectionUrl(vision));

        JsonElement[] mine = await ListAsync(w.Mohamed, Mine);
        Assert.Equal([("VISION", "Returned"), ("SPEECH", "Open")], mine.Select(Row));
        Assert.Equal((vision, w.Diagnosis, w.Student, ReturnReason),
            (mine[0].GetProperty("sectionId").GetGuid(), mine[0].GetProperty("educationalDiagnosisId").GetGuid(), Id(mine[0].GetProperty("student")), Text(mine[0], "returnReason")));
        Assert.Equal(returned.GetProperty("returnedAt").GetDateTimeOffset(), mine[0].GetProperty("since").GetDateTimeOffset());
        Assert.Equal(speech.GetProperty("assignedAt").GetDateTimeOffset(), mine[1].GetProperty("since").GetDateTimeOffset());
        Assert.True(IsNull(mine[1], "returnReason"));

        // Not for the Supervisors, and not of a cancelled diagnosis.
        Assert.Empty(await ListAsync(w.Huda, Mine));
        await ReadAsync(TryCancelAsync(w.Huda, w.Diagnosis));
        Assert.Empty(await ListAsync(w.Mohamed, Mine));
    }

    [Fact]
    public async Task SomeoneWhoLeavesTheCareTeam_NoLongerFillsTheSection_AndItWaitsForSomebodyElse()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement speech = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        Guid psychology = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology, w.MohamedId));
        await ReadAsync(TrySignAsync(w.Mohamed, psychology));
        Assert.Empty(await ListAsync(w.Huda, ToReassign));

        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);

        foreach (HttpClient supervisor in new[] { w.Huda, w.Layla })
        {
            JsonElement waiting = Assert.Single(await ListAsync(supervisor, ToReassign));
            Assert.Equal((Id(speech), w.Diagnosis, "SPEECH", w.Student, w.MohamedId),
                (waiting.GetProperty("sectionId").GetGuid(), waiting.GetProperty("educationalDiagnosisId").GetGuid(), Text(waiting.GetProperty("discipline"), "code"),
                    Id(waiting.GetProperty("student")), Id(waiting.GetProperty("formerAssignee"))));
        }

        foreach (HttpClient other in new[] { w.Omar, w.Ahmed, w.Mohamed })
        {
            Assert.Empty(await ListAsync(other, ToReassign));
        }

        Assert.Empty(await ListAsync(w.Mohamed, Mine));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFoundCode, TrySaveAsync(w.Mohamed, Id(speech)));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFoundCode, TrySignAsync(w.Mohamed, Id(speech)));

        // Both keep the name; only the unsigned one waits.
        JsonElement[] sections = SectionsOf(await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis)));
        Assert.Equal([true, false], sections.Select(s => Is(s, "needsReassign")));
        Assert.Equal(w.MohamedId, Id(sections[1].GetProperty("signedBy")));
        JsonElement open = await GetAsync(w.Huda, SectionUrl(Id(speech)));
        Assert.Equal((true, w.MohamedId), (Is(open, "needsReassign"), Id(open.GetProperty("assignee"))));

        // Given to the same person again, they are back on the care team.
        JsonElement again = await ReadAsync(TryAssignAsync(w.Huda, Id(speech), w.MohamedId));
        Assert.False(Is(again, "needsReassign"));
        Assert.Equal([w.MohamedId], await MembersAsync(w.Huda, w.Student));
        await ReadAsync(TrySignAsync(w.Mohamed, Id(speech)));
        Assert.Empty(await ListAsync(w.Huda, ToReassign));
    }

    [Fact]
    public async Task SomeoneWhoIsInactive_LeavesTheirSectionsWaiting()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid gone = await CreateUserAsync(w.Ahmed, "gone", Teacher, Riyadh);
        Guid section = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, gone));
        Assert.Empty(await ListAsync(w.Huda, ToReassign));

        await SendAsync(w.Ahmed, HttpMethod.Post, $"/api/v1/identity/users/{gone}/deactivate", null, HttpStatusCode.NoContent);

        Assert.Equal(section, Assert.Single(await ListAsync(w.Huda, ToReassign)).GetProperty("sectionId").GetGuid());
        Assert.True(Is(await GetAsync(w.Huda, SectionUrl(section)), "needsReassign"));
    }

    [Fact]
    public async Task AStudentWhoMovesBranch_KeepsTheDiagnosisAndItsAssignments_AndTheNewSupervisorsActOnIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await Factory.UserIdAsync("rami@masara.test");
        JsonElement speech = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, ramiId);
        await ReadAsync(TrySaveAsync(rami, Id(speech), observations: "كتبها رامي."));

        await MoveToJeddahAsync(w.Ahmed, w.Student);

        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFoundCode, w.Huda.GetAsync(TestApi.Url(SectionUrl(Id(speech)))));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFoundCode, TrySignAsync(rami, Id(speech)));
        Assert.Empty(await ListAsync(rami, Mine));
        Assert.Empty(await ListAsync(w.Huda, ToReassign));
        JsonElement there = await GetAsync(w.Omar, SectionUrl(Id(speech)));
        Assert.Equal((ramiId, true, "كتبها رامي.", true), (Id(there.GetProperty("assignee")), Is(there, "needsReassign"), Text(there, "observations"), Is(there, "canFill")));
        Assert.Equal(Id(speech), Assert.Single(await ListAsync(w.Omar, ToReassign)).GetProperty("sectionId").GetGuid());

        // The staff are those of the new branch.
        Guid inJeddah = await CreateUserAsync(w.Ahmed, "jeddahs", Teacher, Jeddah);
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.assignee_not_staff_of_branch", TryAssignAsync(w.Omar, Id(speech), ramiId));
        Assert.False(Is(await ReadAsync(TryAssignAsync(w.Omar, Id(speech), inJeddah)), "needsReassign"));
        Assert.Equal("Submitted", Text(await ReadAsync(TrySignAsync(w.Omar, Id(speech))), "diagnosisState"));
    }

    [Fact]
    public async Task TheLists_RunNoQueryPerRow()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid gone = await CreateUserAsync(w.Ahmed, "gone", Teacher, Riyadh);
        async Task AddDiagnosisAsync(Guid student, Guid diagnosis)
        {
            await PickAsync(w.Huda, diagnosis, w.Entries.Speech, w.MohamedId);
            await PickAsync(w.Huda, diagnosis, w.Entries.Psychology, gone);
            await RemoveMemberAsync(w.Huda, student, gone);
        }

        async Task<Guid> StartForNewStudentAsync(string idNumber)
        {
            Guid student = await RegisterAsync(w.Ahmed, Riyadh, idNumber);
            await AddAsync(w.Huda, student, new { diagnosisId = w.World.Catalog.Autism });
            await AddDiagnosisAsync(student, await StartAsync(w.Huda, student));
            return student;
        }

        await AddDiagnosisAsync(w.Student, w.Diagnosis);
        Assert.Single(await ListAsync(w.Mohamed, Mine));
        Assert.Single(await ListAsync(w.Huda, ToReassign));
        using QueryCounter queries = new();
        await ListAsync(w.Mohamed, Mine);
        int mineForOne = queries.Count;
        queries.Reset();
        await ListAsync(w.Huda, ToReassign);
        int toReassignForOne = queries.Count;
        await StartForNewStudentAsync("1800000002");
        await StartForNewStudentAsync("1800000003");

        // Each list once before it counts: the check of the session is cached for a few seconds only.
        await ListAsync(w.Mohamed, Mine);
        queries.Reset();
        Assert.Equal(3, (await ListAsync(w.Mohamed, Mine)).Length);
        Assert.Equal(mineForOne, queries.Count);
        await ListAsync(w.Huda, ToReassign);
        queries.Reset();
        Assert.Equal(3, (await ListAsync(w.Huda, ToReassign)).Length);
        Assert.Equal(toReassignForOne, queries.Count);
    }

    [Fact]
    public async Task TheOneWhoGetsASection_IsTold_AndNotSomeoneWhoGivesItToThemselves()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId));
        await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology);

        // Giving it to the one who has it is no news.
        await ReadAsync(TryAssignAsync(w.Huda, speech, w.MohamedId));
        await DrainOutboxAsync();

        JsonElement told = Assert.Single(await ToldAsync(w.Mohamed, AssignedKey));
        Assert.Equal(($"/diagnosis/sections/{speech}", w.Student), (Text(told, "link"), told.GetProperty("studentId").GetGuid()));
        AssertNamesTheStudentOnly(told);

        // Huda is also a teacher of the branch.
        Guid huda = await Factory.UserIdAsync("huda@masara.test");
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(w.Ahmed, huda, await Factory.RoleIdAsync(Teacher), Riyadh)).StatusCode);
        await ReadAsync(TryAssignAsync(w.Huda, speech, huda));
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(w.Huda, AssignedKey));
        await AssertInTheAppOnlyAsync();
    }

    [Fact]
    public async Task TheOneWhoSignedAReturnedSection_IsToldWithTheReason_UnlessTheyMayNoLongerFillIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId));
        await ReadAsync(TrySignAsync(w.Mohamed, speech));
        await ReadAsync(TryReturnAsync(w.Huda, speech, "أكمل {student} الملاحظات."));
        await DrainOutboxAsync();

        JsonElement told = Assert.Single(await ToldAsync(w.Mohamed, ReturnedKey));
        Assert.Equal($"/diagnosis/sections/{speech}", Text(told, "link"));
        Assert.Contains("أكمل {student} الملاحظات.", Text(told, "bodyAr"), StringComparison.Ordinal);
        Assert.Contains("أكمل {student} الملاحظات.", Text(told, "bodyEn"), StringComparison.Ordinal);
        Assert.Empty(await ToldAsync(w.Huda, ReturnedKey));

        // What waits in the outbox does not carry the reason.
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where content::text like '%الملاحظات%'"));

        // Not to the one who signed and returned it. Mohamed is told, because it is his to fill.
        await ReadAsync(TrySignAsync(w.Huda, speech));
        await ReadAsync(TryReturnAsync(w.Huda, speech));
        await DrainOutboxAsync();
        Assert.Equal(2, (await ToldAsync(w.Mohamed, ReturnedKey)).Length);
        await ReadAsync(TrySignAsync(w.Mohamed, speech));
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await ReadAsync(TryReturnAsync(w.Huda, speech));
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(w.Huda, ReturnedKey));
        Assert.Equal(2, (await ToldAsync(w.Mohamed, ReturnedKey)).Length);
        await AssertInTheAppOnlyAsync();
    }

    [Fact]
    public async Task TheAssigneeOfASectionSomebodyElseSigned_IsToldOfItsReturnToo_AndNobodyTwice()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        Guid speech = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId));
        await ReadAsync(TrySignAsync(w.Huda, speech));
        await ReadAsync(TryReturnAsync(reem, speech));
        await DrainOutboxAsync();

        // Huda signed it and Mohamed has it.
        foreach (HttpClient told in new[] { w.Huda, w.Mohamed })
        {
            JsonElement message = Assert.Single(await ToldAsync(told, ReturnedKey));
            Assert.Equal($"/diagnosis/sections/{speech}", Text(message, "link"));
            Assert.Contains(ReturnReason, Text(message, "bodyAr"), StringComparison.Ordinal);
            Assert.DoesNotContain("you signed", Text(message, "bodyEn"), StringComparison.Ordinal);
        }

        Assert.Empty(await ToldAsync(reem, ReturnedKey));

        // Mohamed has left the care team: only the signer is told.
        await ReadAsync(TrySignAsync(w.Huda, speech));
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await ReadAsync(TryReturnAsync(reem, speech));
        await DrainOutboxAsync();
        Assert.Equal((2, 1), ((await ToldAsync(w.Huda, ReturnedKey)).Length, (await ToldAsync(w.Mohamed, ReturnedKey)).Length));

        // Huda, who is also a teacher, has it and returns it herself.
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(w.Ahmed, await HudaIdAsync(), await Factory.RoleIdAsync(Teacher), Riyadh)).StatusCode);
        await ReadAsync(TryAssignAsync(reem, speech, await HudaIdAsync()));
        await ReadAsync(TrySignAsync(reem, speech));
        await ReadAsync(TryReturnAsync(w.Huda, speech));
        await DrainOutboxAsync();
        Assert.Equal((2, 1), ((await ToldAsync(w.Huda, ReturnedKey)).Length, (await ToldAsync(reem, ReturnedKey)).Length));
        await AssertInTheAppOnlyAsync();
    }

    [Fact]
    public async Task TheOneWhoReturnedASection_IsToldWhenItIsSignedAgain_OncePerReturn_AndNotOfTheirOwnSignature()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        Guid speech = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId));
        await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology);
        await ReadAsync(TrySignAsync(w.Mohamed, speech));
        await AssertToldAsync(huda: 0, byReem: 0);

        await ReadAsync(TryReturnAsync(w.Huda, speech));
        await AssertToldAsync(huda: 0, byReem: 0);
        await ReadAsync(TrySignAsync(w.Mohamed, speech));
        await AssertToldAsync(huda: 1, byReem: 0);

        JsonElement told = Assert.Single(await ToldAsync(w.Huda, SignedAgainKey));
        Assert.Equal(($"/diagnosis/sections/{speech}", w.Student), (Text(told, "link"), told.GetProperty("studentId").GetGuid()));
        Assert.Equal("وُقّع من جديد القسم الذي أعدتموه من التشخيص التربوي للطالب \u2068سالم خالد محمد التجريبي\u2069.", Text(told, "bodyAr"));
        Assert.Equal("The section you returned in the educational diagnosis of \u2068Salem Khaled Mohammed Test\u2069 is signed again.", Text(told, "bodyEn"));
        AssertNamesTheStudentOnly(told);

        // Only the one who returned it last, and not of a signature of their own.
        await ReadAsync(TryReturnAsync(reem, speech));
        await ReadAsync(TrySignAsync(w.Mohamed, speech));
        await AssertToldAsync(huda: 1, byReem: 1);
        await ReadAsync(TryReturnAsync(w.Huda, speech));
        await ReadAsync(TrySignAsync(w.Huda, speech));
        await AssertToldAsync(huda: 1, byReem: 1);

        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from notifications.templates where \"Key\" = @key", ("key", SignedAgainKey)));
        Assert.Equal(2, await Factory.ScalarAsync<long>(
            "select count(*) from notifications.deliveries d join notifications.notifications n on n.\"Id\" = d.\"NotificationId\" where n.\"TemplateKey\" = @key",
            ("key", SignedAgainKey)));

        async Task AssertToldAsync(int huda, int byReem)
        {
            await DrainOutboxAsync();
            Assert.Equal((huda, byReem, 0, 0), ((await ToldAsync(w.Huda, SignedAgainKey)).Length, (await ToldAsync(reem, SignedAgainKey)).Length,
                (await ToldAsync(w.Mohamed, SignedAgainKey)).Length, (await ToldAsync(w.Layla, SignedAgainKey)).Length));
        }
    }

    [Fact]
    public async Task WhenSigningAgainSubmitsTheDiagnosis_ASupervisorOfTheBranchIsToldOnlyThat_AndTheHeadSupervisorOfTheSection()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId));
        await ReadAsync(TrySignAsync(w.Mohamed, speech));

        await ReadAsync(TryReturnAsync(w.Huda, speech));
        await ReadAsync(TrySignAsync(w.Mohamed, speech));
        await AssertToldAsync(submitted: 2, signedAgain: 0, w.Huda);

        // She is not told of a submitted diagnosis.
        await ReadAsync(TryReturnAsync(w.Layla, speech));
        await ReadAsync(TrySignAsync(w.Mohamed, speech));
        await AssertToldAsync(submitted: 3, signedAgain: 0, w.Huda);
        await AssertToldAsync(submitted: 0, signedAgain: 1, w.Layla);

        async Task AssertToldAsync(int submitted, int signedAgain, HttpClient client)
        {
            await DrainOutboxAsync();
            Assert.Equal((submitted, signedAgain), ((await ToldAsync(client, SubmittedKey)).Length, (await ToldAsync(client, SignedAgainKey)).Length));
        }
    }

    /// <summary>Reem returned it as a Supervisor in Riyadh, and the student is in Jeddah now.</summary>
    [Theory]
    [InlineData(null, 0)]
    [InlineData(BranchManager, 1)]
    [InlineData(AcademicCoordinator, 1)]
    [InlineData(Teacher, 1)]
    [InlineData(OrganizationAdministrator, 1)]
    public async Task TheOneWhoReturnedASection_IsToldThatItIsSignedAgain_OnlyWhileTheyReadIt(string? roleInJeddah, int times)
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        Guid reemId = await Factory.UserIdAsync("reem@masara.test");
        Guid speech = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech));
        await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology);
        await ReadAsync(TrySignAsync(w.Huda, speech));
        await ReadAsync(TryReturnAsync(reem, speech));
        await MoveToJeddahAsync(w.Ahmed, w.Student);
        if (roleInJeddah is not null)
        {
            Guid? branch = roleInJeddah == OrganizationAdministrator ? null : Jeddah;
            Assert.Equal(HttpStatusCode.Created, (await AssignAsync(w.Ahmed, reemId, await Factory.RoleIdAsync(roleInJeddah), branch)).StatusCode);
        }

        if (roleInJeddah == Teacher)
        {
            await AddMemberAsync(w.Omar, w.Student, reemId);
        }

        await ReadAsync(TrySignAsync(w.Omar, speech));
        await DrainOutboxAsync();

        Assert.Equal(times, (await ToldAsync(reem, SignedAgainKey)).Length);
    }

    [Fact]
    public async Task TheSupervisorsOfTheBranch_AreToldOfASubmittedDiagnosis_AndOfSectionsLeftBehind()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        Guid speech = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId));
        await ReadAsync(TrySignAsync(w.Mohamed, speech));
        await DrainOutboxAsync();

        foreach (HttpClient supervisor in new[] { w.Huda, reem })
        {
            JsonElement told = Assert.Single(await ToldAsync(supervisor, SubmittedKey));
            Assert.Equal($"/diagnosis/educational-diagnoses/{w.Diagnosis}", Text(told, "link"));
            AssertNamesTheStudentOnly(told);
        }

        // Nothing is left behind while everything is signed.
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await ReadAsync(TryReturnAsync(w.Huda, speech));
        await ReadAsync(TryAssignAsync(w.Huda, speech, w.MohamedId));
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(reem, LeftKey));

        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await DrainOutboxAsync();
        JsonElement left = Assert.Single(await ToldAsync(reem, LeftKey));
        Assert.Equal(ToReassignPage, Text(left, "link"));
        AssertNamesTheStudentOnly(left);

        // Huda signs the last one herself: she knows.
        await ReadAsync(TrySignAsync(w.Huda, speech));
        await DrainOutboxAsync();
        Assert.Equal(2, (await ToldAsync(reem, SubmittedKey)).Length);
        Assert.Single(await ToldAsync(w.Huda, SubmittedKey));
        Assert.Empty(await ToldAsync(w.Huda, LeftKey));

        // Never the Head Supervisor, nor another branch.
        foreach (HttpClient other in new[] { w.Layla, w.Omar, w.Mohamed })
        {
            Assert.Empty(await ToldAsync(other, SubmittedKey));
            Assert.Empty(await ToldAsync(other, LeftKey));
        }

        await AssertInTheAppOnlyAsync();
    }

    private const string ToReassignPage = "/diagnosis/sections/to-reassign";

    private static (string? Discipline, string? State) Row(JsonElement mine) => (Text(mine.GetProperty("discipline"), "code"), Text(mine, "state"));

    /// <summary>In both languages, with nothing of the diagnosis.</summary>
    private static void AssertNamesTheStudentOnly(JsonElement told)
    {
        foreach (string text in new[] { "titleAr", "titleEn", "bodyAr", "bodyEn" })
        {
            Assert.False(string.IsNullOrWhiteSpace(Text(told, text)), text);
            Assert.All(["SPEECH", "PSYCH", "{", "Mohamed"], word => Assert.DoesNotContain(word, Text(told, text)!, StringComparison.Ordinal));
        }

        Assert.NotEqual(Text(told, "bodyAr"), Text(told, "bodyEn"));
    }

    /// <summary>One text for each key, that of the app, and nothing on its way outside it.</summary>
    private async Task AssertInTheAppOnlyAsync()
    {
        string[] keys = [AssignedKey, ReturnedKey, SubmittedKey, LeftKey];
        Assert.Equal(4, await Factory.ScalarAsync<long>("select count(*) from notifications.templates where \"Key\" = any(@keys)", ("keys", keys)));
        long told = await Factory.ScalarAsync<long>("select count(*) from notifications.notifications where \"TemplateKey\" = any(@keys)", ("keys", keys));
        Assert.NotEqual(0, told);

        // The app is the one delivery of each.
        Assert.Equal(told, await Factory.ScalarAsync<long>(
            "select count(*) from notifications.deliveries d join notifications.notifications n on n.\"Id\" = d.\"NotificationId\" where n.\"TemplateKey\" = any(@keys)",
            ("keys", keys)));
    }
}
