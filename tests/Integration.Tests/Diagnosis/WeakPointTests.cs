using System.Net;
using System.Text.Json;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 74: the weak points of a diagnosis section, the line they are worked out against, and the
/// decisions proposed for them when the section is signed.</summary>
public sealed class WeakPointTests(ApiFactory factory) : SectionTestBase(factory)
{
    [Fact]
    public async Task AtTheLineOf7_TheWeakPoints_AreARatingBelowIt_AQuantityThatMissesItsTarget_AndANo()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        (Guid eye, Guid words, Guid name) = (Id(ItemOf(section, w.Entries.Eye)), Id(ItemOf(section, w.Entries.Words)), Id(ItemOf(section, w.Entries.Name)));

        // An item without an answer is none.
        Assert.Equal(7, Line(section));
        Assert.Empty(WeakPointsOf(section));

        // More words are better, and the target is 20.
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(eye, rating: 6), Answer(words, value: 19.5), YesNo(name, "No")]));
        Assert.Equal(["Entry EYE", "Entry NAME", "Entry WORDS"], WeakPointsOf(section));

        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(eye, rating: 7), Answer(words, value: 20), YesNo(name, "Yes")]));
        Assert.Empty(WeakPointsOf(section));
        Assert.Empty(WeakPointsOf(await GetAsync(w.Huda, SectionUrl(Id(section)))));
    }

    [Fact]
    public async Task ASupervisor_OverridesTheLineOfOneDiagnosis_AndTheOthersKeepThatOfTheSchool()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        (Guid eye, Guid words, Guid name) = (Id(ItemOf(section, w.Entries.Eye)), Id(ItemOf(section, w.Entries.Words)), Id(ItemOf(section, w.Entries.Name)));
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(eye, rating: 6), Answer(words, value: 19), YesNo(name, "No")]));
        Guid other = await StartAsync(w.Huda, await RegisterAsync(w.Ahmed, Riyadh, "1800000002"));
        JsonElement others = await PickAsync(w.Huda, other, w.Entries.Psychology);
        Guid focus = Id(ItemOf(others, w.Entries.Focus));
        await ReadAsync(TrySaveAsync(w.Huda, Id(others), [Answer(focus, rating: 6)]));
        JsonElement diagnosis = await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis));
        Assert.Equal((7, false), (Line(diagnosis), Is(diagnosis, "isLineOverridden")));

        HttpResponseMessage answer = await TrySetLineAsync(w.Huda, w.Diagnosis, 5, Version(diagnosis));

        JsonElement changed = await ReadAsync(Task.FromResult(answer));
        Assert.Equal((5, true), (Line(changed), Is(changed, "isLineOverridden")));
        Assert.NotEqual(Version(diagnosis), Version(changed));
        Assert.Equal($"\"{Version(changed)}\"", answer.Headers.ETag!.Tag);
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TrySetLineAsync(w.Huda, w.Diagnosis, 4, Version(diagnosis)));

        // Only a rating is compared with the line.
        section = await GetAsync(w.Mohamed, SectionUrl(Id(section)));
        Assert.Equal(5, Line(section));
        Assert.Equal(["Entry NAME", "Entry WORDS"], WeakPointsOf(section));
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(eye, rating: 4)]));
        Assert.Equal(["Entry EYE", "Entry NAME", "Entry WORDS"], WeakPointsOf(section));
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(eye, rating: 5)]));
        Assert.Equal(["Entry NAME", "Entry WORDS"], WeakPointsOf(section));
        others = await GetAsync(w.Huda, SectionUrl(Id(others)));
        Assert.Equal(7, Line(others));
        Assert.Equal(["Entry FOCUS"], WeakPointsOf(others));

        foreach (object outside in new object[] { -1, 11, 6.5 })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.educational_diagnoses.line_out_of_range", TrySetLineAsync(w.Huda, w.Diagnosis, outside));
        }

        Assert.Equal(0, Line(await ReadAsync(TrySetLineAsync(w.Huda, w.Diagnosis, 0))));
        Assert.Equal(10, Line(await ReadAsync(TrySetLineAsync(w.Huda, w.Diagnosis, 10))));
        JsonElement back = await ReadAsync(TrySetLineAsync(w.Huda, w.Diagnosis, null));
        Assert.Equal((7, false), (Line(back), Is(back, "isLineOverridden")));
        Assert.Equal(["Entry EYE", "Entry NAME", "Entry WORDS"], WeakPointsOf(await GetAsync(w.Huda, SectionUrl(Id(section)))));
    }

    [Fact]
    public async Task OnlyASupervisor_ChangesTheLine_WhileTheDiagnosisIsOpen_AndItStaysSubmitted()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient manager = await StaffAsync(w.Ahmed, "sara", BranchManager, Riyadh);
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        foreach (HttpClient reader in new[] { w.Mohamed, manager, w.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, "diagnosis.educational_diagnoses.supervisor_only", TrySetLineAsync(reader, w.Diagnosis, 5));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.educational_diagnoses.not_found", TrySetLineAsync(w.Omar, w.Diagnosis, 5));
        await ReadAsync(TrySignAsync(w.Mohamed, Id(section)));
        JsonElement submitted = await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis));

        JsonElement changed = await ReadAsync(TrySetLineAsync(w.Huda, w.Diagnosis, 5));

        Assert.Equal(("Submitted", 5), (Text(changed, "state"), Line(changed)));
        Assert.Equal(Text(submitted, "submittedAt"), Text(changed, "submittedAt"));
        Assert.Equal("Signed", Text(Assert.Single(SectionsOf(changed)), "state"));

        await ReadAsync(TryCancelAsync(w.Huda, w.Diagnosis));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpen, TrySetLineAsync(w.Huda, w.Diagnosis, 6));
    }

    [Fact]
    public async Task TheSigner_ProposesADecisionForEachWeakPoint_UnderTheirOwnName()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await ThreeWeakPointsAsync(w);
        (Guid eye, Guid words, Guid name) = (Id(ItemOf(section, w.Entries.Eye)), Id(ItemOf(section, w.Entries.Words)), Id(ItemOf(section, w.Entries.Name)));
        Assert.All(ItemsOf(section), i => Assert.True(IsNull(i, "proposal")));

        await ReadAsync(TrySignWithAsync(w.Mohamed, Id(section),
        [
            Propose(eye, "AddToIep", 1, " يبدأ بالتواصل البصري. "), Propose(name, "Monitor", 999, "للفريق فقط.", isNoteInternal: true), Propose(words, "NoAction", 3),
        ], Version(section)));

        JsonElement signed = await GetAsync(w.Huda, SectionUrl(Id(section)));
        Assert.Equal("Signed", Text(signed, "state"));
        Assert.Equal([("Entry EYE", "AddToIep", 1), ("Entry NAME", "Monitor", 999), ("Entry WORDS", "NoAction", 3)], ProposalsOf(signed));
        JsonElement[] proposals = [.. ItemsOf(signed).Select(i => i.GetProperty("proposal"))];
        Assert.Equal([("يبدأ بالتواصل البصري.", false), ("للفريق فقط.", true), (null, false)], proposals.Select(p => (Text(p, "note"), Is(p, "isNoteInternal"))));
        Assert.All(proposals, p =>
        {
            Assert.Equal(w.MohamedId, Id(p.GetProperty("proposedBy")));
            AssertNow(p, "proposedAt");
        });
    }

    [Fact]
    public async Task Signing_NeedsOneProposalForEachWeakPoint_WithAPriority()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await ThreeWeakPointsAsync(w);
        (Guid eye, Guid words, Guid name) = (Id(ItemOf(section, w.Entries.Eye)), Id(ItemOf(section, w.Entries.Words)), Id(ItemOf(section, w.Entries.Name)));
        object[] rest = [Propose(name, "Monitor", 2), Propose(words, "NoAction", 3)];

        await AssertRefusedAsync(HttpStatusCode.BadRequest, Undecided, TrySignAsync(w.Mohamed, Id(section)));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, Undecided, TrySignWithAsync(w.Mohamed, Id(section), rest));
        foreach (string decision in new[] { "AddToIep", "Monitor", "NoAction" })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.priority_required",
                TrySignWithAsync(w.Mohamed, Id(section), [Propose(eye, decision), .. rest]));
        }

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.item_not_on_section",
            TrySignWithAsync(w.Mohamed, Id(section), [Propose(Guid.CreateVersion7(), "AddToIep", 1), .. rest]));
        foreach (object outside in new object[] { 0, 1000, -1, 1.5 })
        {
            await AssertInvalidAsync(TrySignWithAsync(w.Mohamed, Id(section), [Propose(eye, "AddToIep", outside), .. rest]), "proposals[0].priority");
        }

        foreach (string? other in new[] { null, "", "addToIep", "1", "Later" })
        {
            await AssertInvalidAsync(TrySignWithAsync(w.Mohamed, Id(section), [.. rest, Propose(eye, other, 1)]), "proposals[2].decision");
        }

        await AssertInvalidAsync(TrySignWithAsync(w.Mohamed, Id(section), [Propose(eye, "AddToIep", 1, new string('س', 2001)), .. rest]), "proposals[0].note");
        await AssertInvalidAsync(TrySignWithAsync(w.Mohamed, Id(section), [new { decision = "AddToIep", priority = 1 }]), "proposals[0].itemId", "proposals[0].isNoteInternal");
        await AssertInvalidAsync(TrySignWithAsync(w.Mohamed, Id(section), [Propose(eye, "AddToIep", 1), Propose(eye, "Monitor", 1), .. rest]), "proposals");
        await AssertInvalidAsync(TrySignWithAsync(w.Mohamed, Id(section), null), "proposals");

        JsonElement read = await GetAsync(w.Huda, SectionUrl(Id(section)));
        Assert.Equal("Open", Text(read, "state"));
        Assert.Empty(ProposalsOf(read));
    }

    [Fact]
    public async Task AStrength_CanBeProposedForTheIep_AndNothingElseIsProposedForIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        (Guid eye, Guid words, Guid name) = (Id(ItemOf(section, w.Entries.Eye)), Id(ItemOf(section, w.Entries.Words)), Id(ItemOf(section, w.Entries.Name)));

        // The words have no answer, and a note is not one.
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(eye, rating: 9), Answer(words, note: "غاب"), YesNo(name, "NotAssessed", "لم يتعاون")]));
        foreach (object refused in new[]
        {
            Propose(eye, "Monitor", 1), Propose(eye, "NoAction"), Propose(words, "AddToIep", 1), Propose(name, "AddToIep", 1), Propose(name, "Monitor", 1),
        })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, NotAllowed, TrySignWithAsync(w.Mohamed, Id(section), [refused]));
        }

        await AssertInvalidAsync(TrySignWithAsync(w.Mohamed, Id(section), [Propose(eye, "AddToIep", 1000)]), "proposals[0].priority");
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(words, value: 25)]));
        JsonElement signed = await ReadAsync(TrySignWithAsync(w.Mohamed, Id(section), [Propose(eye, "AddToIep"), Propose(words, "AddToIep", 4)]));

        Assert.Empty(WeakPointsOf(signed));
        Assert.Equal([("Entry EYE", "AddToIep", null), ("Entry WORDS", "AddToIep", 4)], ProposalsOf(signed));
    }

    [Fact]
    public async Task ToolResults_ItemsNotAssessed_AndChecklistItemsAboveTheAge_AreNeverWeakPoints()
    {
        using SectionWorld w = await SectionWorldAsync();
        await StartedAt39MonthsAsync(w);
        Guid checklist = await CreateChecklistAsync(w, "AGES", w.Entries.Speech,
            Item("Points", "First words", w.Entries.SkillArea, 39), Item("Skips", "Later", w.Entries.SkillArea, 40));
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, checklist));
        (Guid points, Guid skips, Guid name) = (Id(ItemNamed(section, "Points")), Id(ItemNamed(section, "Skips")), Id(ItemOf(section, w.Entries.Name)));

        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(points, "No"), YesNo(skips, "No"), YesNo(name, "NotAssessed", "لم يتعاون")],
            [Tool(w.Entries.Articulation, "2026-10-01", ("Score", "0"))]));

        Assert.Equal(["Points"], WeakPointsOf(section));
        Assert.Equal([(points, "AddToIep", 1)], DefaultsOf(section));
        foreach (string decision in new[] { "AddToIep", "Monitor" })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, NotAllowed,
                TrySignWithAsync(w.Mohamed, Id(section), [Propose(points, "Monitor", 1), Propose(skips, decision, 2)]));
        }

        Assert.Equal("Signed", Text(await ReadAsync(TrySignWithAsync(w.Mohamed, Id(section), [Propose(points, "Monitor", 1)])), "state"));
    }

    [Fact]
    public async Task TheDefaultProposals_OfAChecklist_FollowItsSkillAreas_LowestPercentageFirst_AndTheMemberChangesThem()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid talk = w.Entries.SkillArea;
        Guid domain = (await GetAsync(w.Layla, $"{Catalog}/skill-areas/{talk}")).GetProperty("parentId").GetGuid();
        (Guid move, Guid eat, Guid play) = (await AreaAsync("MOVE"), await AreaAsync("EAT"), await AreaAsync("PLAY"));
        Guid checklist = await CreateChecklistAsync(w, "AREAS", w.Entries.Speech,
            Item("Shares", "Day", play) with { Type = "Rating" }, Item("Points", "Day", talk), Item("Follows", "Day", talk),
            Item("Eats", "Day", eat) with { Type = "Rating" }, Item("Jumps", "Day", move), Item("Balances", "Day", move) with { Type = "Rating" });
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, checklist));
        Assert.Empty(DefaultsOf(section));
        (Guid eye, Guid shares, Guid points, Guid eats, Guid jumps, Guid balances) =
            (IdOf("Entry EYE"), IdOf("Shares"), IdOf("Points"), IdOf("Eats"), IdOf("Jumps"), IdOf("Balances"));

        // MOVE comes to 5, EAT to 20, TALK to 50 and PLAY to 60. EYE is weak too, and no checklist brought it.
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section),
        [
            Answer(eye, rating: 0), Answer(shares, rating: 6), YesNo(points, "No"), YesNo(IdOf("Follows"), "Yes"), Answer(eats, rating: 2),
            YesNo(jumps, "No"), Answer(balances, rating: 1),
        ]));

        Assert.Equal(["Entry EYE", "Shares", "Points", "Eats", "Jumps", "Balances"], WeakPointsOf(section));
        Assert.Equal([(jumps, "AddToIep", 1), (balances, "AddToIep", 1), (eats, "AddToIep", 2), (points, "AddToIep", 3), (shares, "Monitor", 4)], DefaultsOf(section));

        // They are only filled in on the form: what is not sent is not decided.
        await AssertRefusedAsync(HttpStatusCode.BadRequest, Undecided, TrySignWithAsync(w.Mohamed, Id(section), [Propose(eye, "AddToIep", 1)]));
        JsonElement signed = await ReadAsync(TrySignWithAsync(w.Mohamed, Id(section),
        [
            Propose(jumps, "NoAction", 9), Propose(balances, "AddToIep", 1), Propose(eats, "Monitor", 2), Propose(points, "AddToIep", 7),
            Propose(shares, "AddToIep", 1), Propose(eye, "Monitor", 5),
        ]));
        Assert.Equal(
            [("Entry EYE", "Monitor", 5), ("Shares", "AddToIep", 1), ("Points", "AddToIep", 7), ("Eats", "Monitor", 2), ("Jumps", "NoAction", 9), ("Balances", "AddToIep", 1)],
            ProposalsOf(signed));

        Guid IdOf(string item) => Id(ItemNamed(section, item));
        async Task<Guid> AreaAsync(string code) => Id(await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/skill-areas",
            new { code, nameAr = $"مدخل {code}", nameEn = $"Entry {code}", parentId = domain }, HttpStatusCode.Created));
    }

    [Fact]
    public async Task AReturn_KeepsTheProposals_AndSigningAgainReplacesThem()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await ThreeWeakPointsAsync(w);
        (Guid eye, Guid words, Guid name) = (Id(ItemOf(section, w.Entries.Eye)), Id(ItemOf(section, w.Entries.Words)), Id(ItemOf(section, w.Entries.Name)));
        object[] first = [Propose(eye, "AddToIep", 1, "SECRET-FIRST"), Propose(name, "Monitor", 2), Propose(words, "NoAction", 3)];
        await ReadAsync(TrySignWithAsync(w.Mohamed, Id(section), first));

        foreach (HttpClient signer in new[] { w.Mohamed, w.Huda })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, IsSigned, TrySignWithAsync(signer, Id(section), [Propose(eye, "Monitor", 9)]));
        }

        JsonElement returned = await ReadAsync(TryReturnAsync(w.Huda, Id(section)));
        Assert.Equal([("Entry EYE", "AddToIep", 1), ("Entry NAME", "Monitor", 2), ("Entry WORDS", "NoAction", 3)], ProposalsOf(returned));
        Assert.Equal("SECRET-FIRST", Text(ItemOf(returned, w.Entries.Eye).GetProperty("proposal"), "note"));

        // What was proposed before decides nothing: the weak points are those of the answers now.
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(name, "Yes")]));
        Assert.Equal(["Entry EYE", "Entry WORDS"], WeakPointsOf(section));
        Assert.Equal(3, ProposalsOf(section).Length);
        await AssertRefusedAsync(HttpStatusCode.BadRequest, Undecided, TrySignAsync(w.Mohamed, Id(section)));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotAllowed, TrySignWithAsync(w.Mohamed, Id(section), first));
        Assert.Equal(3, ProposalsOf(await GetAsync(w.Huda, SectionUrl(Id(section)))).Length);

        JsonElement again = await ReadAsync(TrySignWithAsync(w.Huda, Id(section), [Propose(eye, "Monitor", 5, "SECRET-SECOND"), Propose(words, "NoAction", 3)]));

        Assert.Equal([("Entry EYE", "Monitor", 5), ("Entry WORDS", "NoAction", 3)], ProposalsOf(again));
        Guid huda = await Factory.UserIdAsync("huda@masara.test");
        Assert.All(ItemsOf(again).Where(i => !IsNull(i, "proposal")), i => Assert.Equal(huda, Id(i.GetProperty("proposal").GetProperty("proposedBy"))));

        // The log has both signings: who proposed what for the item, with which priority, and when.
        JsonElement[] entries = await AuditAsync(w.Ahmed, "ItemProposal");
        JsonElement[] forEye = [.. entries.Where(e => Text(e, "action") == "Create" && e.GetProperty("newValues").GetProperty("SectionItemId").GetGuid() == eye)
            .OrderBy(e => e.GetProperty("timestamp").GetDateTimeOffset())];
        Assert.Equal([(ApiFactory.Mohamed, "AddToIep", 1), ("huda@masara.test", "Monitor", 5)],
            forEye.Select(e => (Text(e, "userEmail")!, Text(e.GetProperty("newValues"), "Decision")!, e.GetProperty("newValues").GetProperty("Priority").GetInt32())));
        Assert.All(forEye, e => AssertNow(e, "timestamp"));
        Assert.Equal(5, entries.Count(e => Text(e, "action") == "Create"));
        Assert.Equal(["huda@masara.test"], entries.Where(e => Text(e, "action") == "Update").Select(e => Text(e, "userEmail")!).Distinct());
        Assert.DoesNotContain("SECRET", string.Concat(entries.Select(e => e.GetRawText())), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASection_IsNotSigned_WhenItsProposalsCannotBeSaved()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        Guid eye = Id(ItemOf(section, w.Entries.Eye));
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(eye, rating: 6)]));
        await ReadAsync(TrySignWithAsync(w.Mohamed, Id(section), [Propose(eye, "AddToIep", 1)]));
        await ReadAsync(TryReturnAsync(w.Huda, Id(section)));

        await WhileNoRowCanBeAddedAsync("item_proposals", async () =>
            Assert.Equal(HttpStatusCode.InternalServerError, (await TrySignWithAsync(w.Mohamed, Id(section), [Propose(eye, "Monitor", 2)])).StatusCode));

        JsonElement read = await GetAsync(w.Huda, SectionUrl(Id(section)));
        Assert.Equal(("Returned", "InProgress"), (Text(read, "state"), Text(read, "diagnosisState")));
        Assert.Equal([("Entry EYE", "AddToIep", 1)], ProposalsOf(read));
    }

    [Fact]
    public async Task NobodyProposesDecisions_OnASectionThatIsNotTheirs_ExceptASupervisor()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient manager = await StaffAsync(w.Ahmed, "sara", BranchManager, Riyadh);
        using HttpClient member = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        await SendAsync(w.Huda, HttpMethod.Post, TeamOf(w.Student), new { userId = await Factory.UserIdAsync("rami@masara.test") }, HttpStatusCode.Created);
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        Guid eye = Id(ItemOf(section, w.Entries.Eye));
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(eye, rating: 6)]));
        object[] proposals = [Propose(eye, "AddToIep", 1)];

        foreach (HttpClient reader in new[] { member, manager, w.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, NotYours, TrySignWithAsync(reader, Id(section), proposals));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFoundCode, TrySignWithAsync(w.Omar, Id(section), proposals));

        // It was given to Mohamed, and Huda is the one who signs.
        JsonElement signed = await ReadAsync(TrySignWithAsync(w.Huda, Id(section), proposals));
        Assert.Equal(await Factory.UserIdAsync("huda@masara.test"), Id(ItemOf(signed, w.Entries.Eye).GetProperty("proposal").GetProperty("proposedBy")));
    }

    [Fact]
    public async Task AChangeOfTheLine_CountsForTheNextSignature_AndLeavesASignedSectionAsItIs()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        Guid eye = Id(ItemOf(section, w.Entries.Eye));
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(eye, rating: 6)]));
        await ReadAsync(TrySetLineAsync(w.Huda, w.Diagnosis, 5));

        // The form still showed a weak point.
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotAllowed, TrySignWithAsync(w.Mohamed, Id(section), [Propose(eye, "Monitor", 1)], Version(section)));
        await ReadAsync(TrySignAsync(w.Mohamed, Id(section), Version(section)));

        await ReadAsync(TrySetLineAsync(w.Huda, w.Diagnosis, 8));
        JsonElement signed = await GetAsync(w.Mohamed, SectionUrl(Id(section)));
        Assert.Equal("Signed", Text(signed, "state"));
        Assert.Equal(["Entry EYE"], WeakPointsOf(signed));
        Assert.Empty(ProposalsOf(signed));

        // The log says who set which line.
        JsonElement[] changes = [.. (await AuditAsync(w.Ahmed, "EducationalDiagnosis", w.Diagnosis))
            .Where(e => Text(e, "action") == "Update" && e.GetProperty("newValues").TryGetProperty("WeakPointLineOverride", out _))
            .OrderBy(e => e.GetProperty("timestamp").GetDateTimeOffset())];
        Assert.Equal([5, 8], changes.Select(e => e.GetProperty("newValues").GetProperty("WeakPointLineOverride").GetInt32()));
        Assert.Equal(5, changes[1].GetProperty("oldValues").GetProperty("WeakPointLineOverride").GetInt32());
        Assert.All(changes, e =>
        {
            Assert.Equal("huda@masara.test", Text(e, "userEmail"));
            AssertNow(e, "timestamp");
        });
    }

    private const string Undecided = "diagnosis.sections.weak_points_undecided";
    private const string NotAllowed = "diagnosis.sections.proposal_not_allowed";

    /// <summary>Mohamed's section of Speech with a weak point of each type: EYE, NAME and WORDS.</summary>
    private static async Task<JsonElement> ThreeWeakPointsAsync(SectionWorld w)
    {
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        return await ReadAsync(TrySaveAsync(w.Mohamed, Id(section),
        [
            Answer(Id(ItemOf(section, w.Entries.Eye)), rating: 6), Answer(Id(ItemOf(section, w.Entries.Words)), value: 19), YesNo(Id(ItemOf(section, w.Entries.Name)), "No"),
        ]));
    }

    /// <summary>Salem was born on 2016-03-10.</summary>
    private Task StartedAt39MonthsAsync(SectionWorld w) =>
        Factory.ExecuteAsync("update diagnosis.educational_diagnoses set \"StartedAt\" = '2019-06-15T09:00:00Z' where \"Id\" = @id", ("id", w.Diagnosis));

    private static object Propose(Guid itemId, string? decision, object? priority = null, string? note = null, bool isNoteInternal = false) =>
        new { itemId, decision, priority, note, isNoteInternal };

    private static (string Item, string Decision, int? Priority)[] ProposalsOf(JsonElement section) =>
    [
        .. ItemsOf(section).Where(i => !IsNull(i, "proposal")).Select(i => (Text(i, "nameEn")!, Text(i.GetProperty("proposal"), "decision")!,
            IsNull(i.GetProperty("proposal"), "priority") ? (int?)null : i.GetProperty("proposal").GetProperty("priority").GetInt32())),
    ];

    private static (Guid Item, string Decision, int Priority)[] DefaultsOf(JsonElement section) =>
    [
        .. section.GetProperty("defaultProposals").EnumerateArray()
            .Select(p => (p.GetProperty("itemId").GetGuid(), Text(p, "decision")!, p.GetProperty("priority").GetInt32())),
    ];

    private static Task<HttpResponseMessage> TrySetLineAsync(HttpClient client, Guid diagnosis, object? line, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Put, $"{DiagnosisUrl(diagnosis)}/weak-point-line", new { line }, version);

    private static int Line(JsonElement of) => of.GetProperty("weakPointLine").GetInt32();

    private static string[] WeakPointsOf(JsonElement section) => [.. ItemsOf(section).Where(i => Is(i, "isWeakPoint")).Select(i => Text(i, "nameEn")!)];
}
