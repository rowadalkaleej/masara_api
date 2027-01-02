using System.Net;
using System.Text.Json;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 76: the skill items a Supervisor asks the guardians about, and their answers, which are for
/// information only.</summary>
public sealed class ParentItemsTests(ApiFactory factory) : GuardianViewTestBase(factory)
{
    private const string Off = "diagnosis.parent_items.off";
    private const string Closed = "diagnosis.parent_items.closed";
    private const string NotAsked = "diagnosis.parent_items.item_not_asked";
    private const string ToAnswer = $"{Diagnosis}/my-children/parent-items-to-answer";
    private const string QuestionsKey = "diagnosis.questions_from_school";

    [Fact]
    public async Task ParentItems_AreOffByDefault_AndASupervisorTurnsThemOnByChoosingItems_AndOffAgain()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Asked a = await SectionAsync(w);
        Guid psychology = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology));

        JsonElement off = await GetAsync(w.Huda, ItemsUrl(w.Diagnosis));
        Assert.Equal("askedAt askedBy canChoose isOn items version", Fields(off));
        Assert.Equal((false, true, 0u), (Is(off, "isOn"), Is(off, "canChoose"), Version(off)));
        Assert.True(IsNull(off, "askedBy") && IsNull(off, "askedAt"));

        // Every item of every section, to choose from.
        JsonElement[] items = ListOf(off, "items");
        Assert.Equal([a.Section, a.Section, a.Section, psychology], items.Select(i => i.GetProperty("sectionId").GetGuid()));
        Assert.All(items, i => Assert.Equal("answer discipline isChosen itemId nameAr nameEn sectionId type unit", Fields(i)));
        Assert.All(items, i => Assert.True(!Is(i, "isChosen") && IsNull(i, "answer")));
        JsonElement words = Of(off, a.Words);
        Assert.Equal(("SPEECH", "مدخل WORDS", "Entry WORDS", "Quantity", "words"),
            (Text(words.GetProperty("discipline"), "code"), Text(words, "nameAr"), Text(words, "nameEn"), Text(words, "type"), Text(words.GetProperty("unit"), "en")));
        Assert.Empty(await ListAsync(guardian, AskedUrl(w.Student)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Off, TryAnswerAsync(guardian, w, [Said(a.Eye, rating: 5)]));

        HttpResponseMessage answer = await TryChooseAsync(w.Huda, w.Diagnosis, [a.Words, a.Eye], 0);

        JsonElement on = await ReadAsync(Task.FromResult(answer));
        Assert.Equal($"\"{Version(on)}\"", answer.Headers.ETag!.Tag);
        Assert.Equal((true, true, await HudaIdAsync()), (Is(on, "isOn"), Is(on, "canChoose"), Id(on.GetProperty("askedBy"))));
        AssertNow(on, "askedAt");
        Assert.Equal(new[] { a.Eye, a.Words }.Order(), ListOf(on, "items").Where(i => Is(i, "isChosen")).Select(ItemId).Order());
        Assert.Equal(4, ListOf(on, "items").Length);
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryChooseAsync(w.Huda, w.Diagnosis, [], 0));

        JsonElement asked = Assert.Single(await ListAsync(guardian, AskedUrl(w.Student)));
        Assert.Equal(new[] { a.Eye, a.Words }.Order(), ListOf(asked, "items").Select(ItemId).Order());

        // None turns them off.
        JsonElement none = await ReadAsync(TryChooseAsync(w.Layla, w.Diagnosis, [], Version(on)));
        Assert.False(Is(none, "isOn"));
        Assert.True(IsNull(none, "askedBy") && IsNull(none, "askedAt"));
        Assert.Empty(await ListAsync(guardian, AskedUrl(w.Student)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Off, TryAnswerAsync(guardian, w, [Said(a.Eye, rating: 5)]));

        JsonElement[] choices = await AuditAsync(w.Ahmed, "ParentItemsRequest", w.Diagnosis);
        Assert.Equal([("Create", "huda@masara.test"), ("Update", "layla@masara.test")],
            choices.OrderBy(e => Text(e, "action"), StringComparer.Ordinal).Select(e => (Text(e, "action"), Text(e, "userEmail"))));
        JsonElement[] eye = await AuditAsync(w.Ahmed, "ParentItem", a.Eye);
        Assert.Equal(["False", "True"], eye.Select(e => e.GetProperty("newValues").GetProperty("IsChosen").ToString()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task TheGuardian_IsAskedTheItemsOnly_AndStillSeesNothingOfTheSections()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Submitted s = await SubmitAsync(w);
        string before = (await ViewAsync(guardian, w.Student)).GetRawText();

        // All sections are signed and it waits for its approval: they can still be asked.
        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [s.Eye, s.Words]));

        JsonElement[] list = await ListAsync(guardian, AskedUrl(w.Student));
        JsonElement asked = Assert.Single(list);
        Assert.Equal("educationalDiagnosisId items ratingMeanings version", Fields(asked));
        Assert.Equal(w.Diagnosis, asked.GetProperty("educationalDiagnosisId").GetGuid());
        Assert.NotEmpty(ListOf(asked, "ratingMeanings"));
        Assert.All(ListOf(asked, "items"), i => Assert.Equal("answer itemId nameAr nameEn note rating type unit value", Fields(i)));
        JsonElement words = Of(asked, s.Words);
        Assert.Equal(("مدخل WORDS", "Entry WORDS", "Quantity", "كلمة"), (Text(words, "nameAr"), Text(words, "nameEn"), Text(words, "type"), Text(words.GetProperty("unit"), "ar")));

        // The school rated EYE with 6 and counted 19 words.
        Assert.All(ListOf(asked, "items"), i => Assert.True(IsNull(i, "rating") && IsNull(i, "value") && IsNull(i, "answer") && IsNull(i, "note")));
        AssertWithout(asked, "SECRET", "SPEECH", "discipline", "target", "Entry NAME", "ASD", "Al-Otaibi", s.Section.ToString());

        JsonElement answered = await ReadAsync(TryAnswerAsync(guardian, w, [Said(s.Eye, rating: 9)]));
        Assert.Equal(9, Of(answered, s.Eye).GetProperty("rating").GetInt32());
        AssertWithout(answered, "SECRET", "SPEECH", "discipline", "target");
        Assert.Equal(before, (await ViewAsync(guardian, w.Student)).GetRawText());
        await AssertRefusedAsync(HttpStatusCode.NotFound, DiagnosisNotFound, guardian.GetAsync(TestApi.Url(MyDiagnosis(w.Student, w.Diagnosis))));
    }

    [Fact]
    public async Task TheQuestions_ComeWithTheWordingOfTheRatingsOfNow_AlsoOfASignedSection()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Submitted s = await SubmitAsync(w);
        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [s.Eye]));

        await RewordAsync(w, "Some help");

        Assert.Equal("Some help", WordingOf(Assert.Single(await ListAsync(guardian, AskedUrl(w.Student)))));
        Assert.Equal("Partial help", WordingOf(await GetAsync(w.Huda, SectionUrl(s.Section))));
    }

    [Fact]
    public async Task TheGuardians_ShareOneSetOfAnswers_AndEachAnswerKeepsWhoGaveIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient father = await GuardianAsync(SalemsPhone);
        using HttpClient mother = await MotherAsync(w.Ahmed, w.Student);
        Guid fatherId = await GuardianIdAsync();
        Guid motherId = await Factory.UserIdAsync("mother@masara.test");
        Asked a = await SectionAsync(w);
        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [a.Eye, a.Words, a.Name]));
        uint start = Version(Assert.Single(await ListAsync(father, AskedUrl(w.Student))));

        HttpResponseMessage response = await TryAnswerAsync(father, w,
            [Said(a.Eye, rating: 4, note: " ينظر إلينا قليلاً. "), Said(a.Words, value: 12.5), Said(a.Name)], start);

        JsonElement first = await ReadAsync(Task.FromResult(response));
        Assert.Equal($"\"{Version(first)}\"", response.Headers.ETag!.Tag);
        Assert.NotEqual(start, Version(first));
        Assert.Equal((4, "ينظر إلينا قليلاً."), (Of(first, a.Eye).GetProperty("rating").GetInt32(), Text(Of(first, a.Eye), "note")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryAnswerAsync(mother, w, [Said(a.Eye, rating: 1)], start));

        // She sees his answers, sends them back with one of her own changed, and gives the one that was left out.
        Assert.Equal(first.GetRawText(), Assert.Single(await ListAsync(mother, AskedUrl(w.Student))).GetRawText());
        JsonElement staff = await GetAsync(w.Huda, ItemsUrl(w.Diagnosis));
        string his = Of(staff, a.Eye).GetProperty("answer").GetRawText();
        JsonElement second = await ReadAsync(TryAnswerAsync(mother, w,
            [Said(a.Eye, rating: 4, note: "ينظر إلينا قليلاً."), Said(a.Words, value: 15), Said(a.Name, answer: "Yes")], Version(first)));

        staff = await GetAsync(w.Huda, ItemsUrl(w.Diagnosis));
        JsonElement eye = Of(staff, a.Eye).GetProperty("answer");
        Assert.Equal("answer answeredAt answeredBy note rating value", Fields(eye));
        Assert.Equal(his, eye.GetRawText());
        Assert.Equal((4, fatherId), (eye.GetProperty("rating").GetInt32(), Id(eye.GetProperty("answeredBy"))));
        AssertNow(eye, "answeredAt");
        JsonElement words = Of(staff, a.Words).GetProperty("answer");
        Assert.Equal((15m, motherId), (words.GetProperty("value").GetDecimal(), Id(words.GetProperty("answeredBy"))));
        JsonElement name = Of(staff, a.Name).GetProperty("answer");
        Assert.Equal(("Yes", motherId), (Text(name, "answer"), Id(name.GetProperty("answeredBy"))));

        // Nothing in an entry takes the answer back, an item left out keeps its own, and nothing new is no new version.
        JsonElement third = await ReadAsync(TryAnswerAsync(father, w, [Said(a.Name)]));
        Assert.True(IsNull(Of(third, a.Name), "answer"));
        Assert.Equal(15m, Of(third, a.Words).GetProperty("value").GetDecimal());
        Assert.NotEqual(Version(second), Version(third));
        Assert.Equal(Version(third), Version(await ReadAsync(TryAnswerAsync(mother, w, [Said(a.Eye, rating: 4, note: "ينظر إلينا قليلاً.")]))));
        staff = await GetAsync(w.Huda, ItemsUrl(w.Diagnosis));
        Assert.True(IsNull(Of(staff, a.Name), "answer"));
        Assert.Equal(his, Of(staff, a.Eye).GetProperty("answer").GetRawText());

        // Both at the same moment, from the same page.
        HttpResponseMessage[] together = await SendTogetherAsync(w.Diagnosis,
            () => TryAnswerAsync(father, w, [Said(a.Eye, rating: 2)], Version(third)), () => TryAnswerAsync(mother, w, [Said(a.Eye, rating: 3)], Version(third)));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], together.Select(r => r.StatusCode).Order());
    }

    [Fact]
    public async Task AnAnswerThatDoesNotFit_IsRefused_AndNothingOfItIsSaved()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Asked a = await SectionAsync(w);
        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [a.Eye, a.Words]));
        object fits = Said(a.Words, value: 3);

        foreach (object wrong in new[] { Said(a.Eye, value: 5), Said(a.Eye, answer: "Yes"), Said(a.Words, rating: 5) })
        {
            object[] answers = wrong.ToString()!.Contains(a.Words.ToString(), StringComparison.Ordinal) ? [wrong] : [fits, wrong];
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.parent_items.answer_does_not_fit", TryAnswerAsync(guardian, w, answers));
        }

        foreach (object rating in new object[] { -1, 11, 6.5 })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.parent_items.rating_out_of_range",
                TryAnswerAsync(guardian, w, [fits, Said(a.Eye, rating: rating)]));
        }

        // On the section but not chosen, and not there at all.
        foreach (Guid other in new[] { a.Name, Guid.CreateVersion7() })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, NotAsked, TryAnswerAsync(guardian, w, [fits, Said(other)]));
        }

        // The fields as they were sent.
        await AssertInvalidAsync(TryAnswerAsync(guardian, w, null), "answers");
        await AssertInvalidAsync(TryAnswerAsync(guardian, w, [fits, fits]), "answers");
        await AssertInvalidAsync(TryAnswerAsync(guardian, w, [fits, null]), "answers[1]");
        await AssertInvalidAsync(TryAnswerAsync(guardian, w, [fits, Said(null, rating: 5)]), "answers[1].itemId");
        await AssertInvalidAsync(TryAnswerAsync(guardian, w, [fits, Said(a.Eye, note: new string('أ', 2001))]), "answers[1].note");
        foreach (string answer in new[] { "NotAssessed", "yes", "0", "" })
        {
            await AssertInvalidAsync(TryAnswerAsync(guardian, w, [fits, Said(a.Eye, answer: answer)]), "answers[1].answer");
        }

        await AssertInvalidAsync(TryChooseAsync(w.Huda, w.Diagnosis, null), "itemIds");
        Guid others = await StartAsync(w.Huda, await RegisterAsync(w.Ahmed, Riyadh, "1800000002"));
        JsonElement elsewhere = await PickAsync(w.Huda, others, w.Entries.Psychology);
        foreach (Guid item in new[] { Id(ItemsOf(elsewhere)[0]), w.Entries.Eye, Guid.CreateVersion7() })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.parent_items.item_not_in_diagnosis", TryChooseAsync(w.Huda, w.Diagnosis, [a.Name, item]));
        }

        JsonElement asked = Assert.Single(await ListAsync(guardian, AskedUrl(w.Student)));
        Assert.Equal(new[] { a.Eye, a.Words }.Order(), ListOf(asked, "items").Select(ItemId).Order());
        Assert.All(ListOf(asked, "items"), i => Assert.True(IsNull(i, "rating") && IsNull(i, "value") && IsNull(i, "note")));
        await ReadAsync(TryAnswerAsync(guardian, w, [Said(a.Eye, note: new string('أ', 2000))]));
    }

    [Fact]
    public async Task TheAnswers_ChangeNoScore_NoWeakPoint_AndNoPercentage()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Guid checklist = await CreateChecklistAsync(w, "EARLY", w.Entries.Speech,
            Item("Points", "Understands", w.Entries.SkillArea), Item("Follows", "Understands", w.Entries.SkillArea), Item("Asks", "Understands", w.Entries.SkillArea));
        JsonElement section = await ThreeWeakPointsAsync(w);
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, checklist));
        (Guid points, Guid follows, Guid asks) = (Id(ItemNamed(section, "Points")), Id(ItemNamed(section, "Follows")), Id(ItemNamed(section, "Asks")));
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(points, "Yes"), YesNo(follows, "No")]));
        string before = await StaffPagesAsync();
        Assert.Contains("\"percentage\":50", before, StringComparison.Ordinal);

        // The opposite of what the school found, and an answer where the school has none.
        (Guid eye, Guid words, Guid name) = (Id(ItemOf(section, w.Entries.Eye)), Id(ItemOf(section, w.Entries.Words)), Id(ItemOf(section, w.Entries.Name)));
        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [eye, words, name, points, follows, asks]));
        await ReadAsync(TryAnswerAsync(guardian, w,
        [
            Said(eye, rating: 10), Said(words, value: 100), Said(name, answer: "Yes"), Said(points, answer: "No"), Said(follows, answer: "Yes"), Said(asks, answer: "Yes"),
        ]));

        Assert.Equal(before, await StaffPagesAsync());

        // Mohamed signs the version he had, for the same four weak points.
        await ReadAsync(TrySignWithAsync(w.Mohamed, Id(section),
            [Propose(eye, "Monitor", 1), Propose(words, "Monitor", 2), Propose(name, "Monitor", 3), Propose(follows, "Monitor", 4)]));
        string review = (await ReviewAsync(w.Huda, w.Diagnosis)).GetRawText();
        await ReadAsync(TryAnswerAsync(guardian, w, [Said(eye), Said(follows)]));
        Assert.Equal(review, (await ReviewAsync(w.Huda, w.Diagnosis)).GetRawText());

        async Task<string> StaffPagesAsync() =>
            (await GetAsync(w.Huda, SectionUrl(Id(section)))).GetRawText() + (await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis))).GetRawText();
    }

    [Fact]
    public async Task ParentItems_CloseWhenTheDiagnosisIsApproved_AndTheAnswersStayOnFile()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Submitted s = await SubmitAsync(w);
        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [s.Eye, s.Words]));
        await ReadAsync(TryAnswerAsync(guardian, w, [Said(s.Eye, rating: 9)]));
        Assert.Equal([(w.Student, 1)], await WaitingAsync(guardian));

        // WORDS has no answer, which holds nothing up.
        await ApproveAsync(s);

        Assert.Empty(await WaitingAsync(guardian));
        await AssertClosedAsync(w, guardian, s.Eye);
        JsonElement read = await GetAsync(w.Huda, ItemsUrl(w.Diagnosis));
        Assert.Equal((true, false), (Is(read, "isOn"), Is(read, "canChoose")));
        Assert.Equal(new[] { s.Eye, s.Words }.Order(), ListOf(read, "items").Select(ItemId).Order());
        Assert.Equal(9, Of(read, s.Eye).GetProperty("answer").GetProperty("rating").GetInt32());
        AssertWithout(await GetAsync(guardian, MyDiagnosis(w.Student, w.Diagnosis)), "parent", "answeredBy");
    }

    [Fact]
    public async Task ParentItems_CloseWhenTheDiagnosisIsCancelled()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Asked a = await SectionAsync(w);
        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [a.Eye]));

        await ReadAsync(TryCancelAsync(w.Huda, w.Diagnosis));

        await AssertClosedAsync(w, guardian, a.Eye);
        Assert.Empty(await WaitingAsync(guardian));
        Assert.Equal([a.Eye], ListOf(await GetAsync(w.Huda, ItemsUrl(w.Diagnosis)), "items").Select(ItemId));
    }

    [Fact]
    public async Task AnItemTakenOffItsSection_IsNoLongerAsked_AndOneNoLongerChosenKeepsItsAnswer()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await GrantItemsEditAsync(w.Ahmed, w.MohamedId, Riyadh);
        Asked a = await SectionAsync(w);
        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [a.Eye, a.Words, a.Name]));
        await ReadAsync(TryAnswerAsync(guardian, w, [Said(a.Words, value: 12)]));
        Assert.Equal([(w.Student, 2)], await WaitingAsync(guardian));

        await ReadAsync(TryRemoveItemAsync(w.Mohamed, a.Section, a.Eye));

        Assert.Equal([(w.Student, 1)], await WaitingAsync(guardian));
        Assert.Equal(new[] { a.Words, a.Name }.Order(), ListOf(Assert.Single(await ListAsync(guardian, AskedUrl(w.Student))), "items").Select(ItemId).Order());
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotAsked, TryAnswerAsync(guardian, w, [Said(a.Eye, rating: 5)]));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.parent_items.item_not_in_diagnosis", TryChooseAsync(w.Huda, w.Diagnosis, [a.Eye]));

        // The staff still read an answer to what is no longer chosen, and choosing the item again brings it back.
        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [a.Name]));
        JsonElement read = await GetAsync(w.Mohamed, ItemsUrl(w.Diagnosis));
        Assert.Equal(new[] { a.Words, a.Name }.Order(), ListOf(read, "items").Select(ItemId).Order());
        Assert.Equal((false, 12m), (Is(Of(read, a.Words), "isChosen"), Of(read, a.Words).GetProperty("answer").GetProperty("value").GetDecimal()));
        AssertWithout(Assert.Single(await ListAsync(guardian, AskedUrl(w.Student))), "WORDS");
        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [a.Words]));
        Assert.Equal(12m, Of(Assert.Single(await ListAsync(guardian, AskedUrl(w.Student))), a.Words).GetProperty("value").GetDecimal());
        Assert.Empty(await WaitingAsync(guardian));

        // With its last item gone nothing is asked.
        await ReadAsync(TryRemoveItemAsync(w.Mohamed, a.Section, a.Words));
        Assert.False(Is(await GetAsync(w.Huda, ItemsUrl(w.Diagnosis)), "isOn"));
        Assert.Empty(await ListAsync(guardian, AskedUrl(w.Student)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Off, TryAnswerAsync(guardian, w, [Said(a.Words, value: 1)]));
    }

    [Fact]
    public async Task WhatIsHiddenFromTheGuardian_IsNotAsked_AndComesBackWithItsAnswersWhenItIsShown()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Asked a = await SectionAsync(w);
        JsonElement psychology = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology);
        Guid focus = Id(ItemOf(psychology, w.Entries.Focus));
        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [a.Eye, a.Words, focus]));
        await ReadAsync(TryAnswerAsync(guardian, w, [Said(a.Eye, rating: 4), Said(focus, rating: 8)]));
        uint open = Version(Assert.Single(await ListAsync(guardian, AskedUrl(w.Student))));

        // The items of a hidden section are like those that are not chosen, and an open form with them is out of date.
        await HideAsync(w.Huda, OfSection, Id(psychology));
        await AssertAskedAsync(a.Eye, a.Words);
        Assert.Equal([(w.Student, 1)], await WaitingAsync(guardian));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryAnswerAsync(guardian, w, [Said(a.Words, value: 5), Said(focus, rating: 1)], open));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotAsked, TryAnswerAsync(guardian, w, [Said(focus, rating: 1)]));

        // A hidden diagnosis asks nothing at all. The Supervisor still chooses.
        await HideAsync(w.Huda, OfDiagnosis, w.Diagnosis);
        await AssertAskedAsync();
        Assert.Empty(await WaitingAsync(guardian));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Off, TryAnswerAsync(guardian, w, [Said(a.Words, value: 5)]));
        JsonElement staff = await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [a.Eye, a.Words, a.Name, focus]));
        Assert.True(Is(staff, "isOn"));
        Assert.Equal(8, Of(staff, focus).GetProperty("answer").GetProperty("rating").GetInt32());
        await AssertAskedAsync();

        // Shown again, each brings back its own.
        await HideAsync(w.Huda, OfDiagnosis, w.Diagnosis, isHidden: false);
        await AssertAskedAsync(a.Eye, a.Words, a.Name);
        Assert.Equal([(w.Student, 2)], await WaitingAsync(guardian));
        await HideAsync(w.Huda, OfSection, Id(psychology), isHidden: false);
        await AssertAskedAsync(a.Eye, a.Words, a.Name, focus);
        JsonElement asked = Assert.Single(await ListAsync(guardian, AskedUrl(w.Student)));
        Assert.Equal((4, 8), (Of(asked, a.Eye).GetProperty("rating").GetInt32(), Of(asked, focus).GetProperty("rating").GetInt32()));

        // With every chosen item in a hidden section, nothing is asked.
        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [focus]));
        await HideAsync(w.Huda, OfSection, Id(psychology));
        await AssertAskedAsync();
        await AssertRefusedAsync(HttpStatusCode.Conflict, Off, TryAnswerAsync(guardian, w, [Said(focus, rating: 1)]));

        async Task AssertAskedAsync(params Guid[] items) =>
            Assert.Equal(items.Order(), (await ListAsync(guardian, AskedUrl(w.Student))).SelectMany(d => ListOf(d, "items")).Select(ItemId).Order());
    }

    [Fact]
    public async Task AnItemTakenOffItsSection_LeavesTheChoice_SoAnOpenFormIsInConflict_AndWhoAskedStays()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await GrantItemsEditAsync(w.Ahmed, w.MohamedId, Riyadh);
        Asked a = await SectionAsync(w);
        JsonElement chosen = await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [a.Eye, a.Words]));

        // One that is not asked about disturbs nobody.
        await ReadAsync(TryRemoveItemAsync(w.Mohamed, a.Section, a.Name));
        Assert.Equal(Version(chosen), Version(await GetAsync(w.Huda, ItemsUrl(w.Diagnosis))));

        await ReadAsync(TryRemoveItemAsync(w.Mohamed, a.Section, a.Eye));

        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict,
            TryAnswerAsync(guardian, w, [Said(a.Eye, rating: 5), Said(a.Words, value: 12)], Version(chosen)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryChooseAsync(w.Huda, w.Diagnosis, [a.Eye, a.Words], Version(chosen)));
        JsonElement left = Assert.Single(await AuditAsync(w.Ahmed, "ParentItem", a.Eye), e => Text(e, "action") == "Update");
        Assert.Equal((ApiFactory.Mohamed, "False"), (Text(left, "userEmail"), left.GetProperty("newValues").GetProperty("IsChosen").ToString()));

        // Layla saves what is there.
        JsonElement before = await GetAsync(w.Layla, ItemsUrl(w.Diagnosis));
        JsonElement after = await ReadAsync(TryChooseAsync(w.Layla, w.Diagnosis, [a.Words], Version(before)));
        Assert.Equal(before.GetRawText(), after.GetRawText());
        Assert.Equal(await HudaIdAsync(), Id(after.GetProperty("askedBy")));
        Assert.Equal(chosen.GetProperty("askedAt").GetDateTimeOffset(), after.GetProperty("askedAt").GetDateTimeOffset(), TimeSpan.FromMilliseconds(1));
        Assert.Single(await AuditAsync(w.Ahmed, "ParentItemsRequest", w.Diagnosis));
    }

    [Fact]
    public async Task OnlyASupervisorChooses_EveryReaderReads_AndOnlyTheChildsGuardianAnswers()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        using HttpClient sara = await SaraAsync();
        using HttpClient nora = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);
        using HttpClient withoutAccess = await MotherAsync(w.Ahmed, w.Student, hasAccess: false);
        using HttpClient admin = await AdminAsync();
        Asked a = await SectionAsync(w);
        await ReadAsync(TryChooseAsync(w.Layla, w.Diagnosis, [a.Eye]));
        await ReadAsync(TryAnswerAsync(guardian, w, [Said(a.Eye, rating: 3)]));

        foreach (HttpClient reader in new[] { w.Mohamed, sara, nora, w.Ahmed })
        {
            JsonElement read = await GetAsync(reader, ItemsUrl(w.Diagnosis));
            Assert.Equal((true, false), (Is(read, "isOn"), Is(read, "canChoose")));
            JsonElement item = Assert.Single(ListOf(read, "items"));
            Assert.Equal((a.Eye, 3), (ItemId(item), item.GetProperty("answer").GetProperty("rating").GetInt32()));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, "diagnosis.parent_items.supervisor_only", TryChooseAsync(reader, w.Diagnosis, []));
        }

        foreach (HttpClient outsider in new[] { w.Omar, guardian, withoutAccess, admin })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, DiagnosisNotFound, outsider.GetAsync(TestApi.Url(ItemsUrl(w.Diagnosis))));
            await AssertRefusedAsync(HttpStatusCode.NotFound, DiagnosisNotFound, TryChooseAsync(outsider, w.Diagnosis, []));
        }

        foreach (HttpClient other in new[] { w.Huda, w.Layla, w.Mohamed, w.Ahmed, withoutAccess, admin })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, StudentNotFound, TryAnswerAsync(other, w, [Said(a.Eye, rating: 1)]));
            Assert.Empty(await WaitingAsync(other));
        }

        // The diagnosis of another student, under the guardian's own child.
        Guid others = await StartAsync(w.Huda, await RegisterAsync(w.Ahmed, Riyadh, "1800000002"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, DiagnosisNotFound,
            SendVersionedAsync(guardian, HttpMethod.Put, $"{AskedUrl(w.Student)}/{others}", new { answers = Array.Empty<object>() }, null));
        Assert.Equal(3, Of(await GetAsync(w.Huda, ItemsUrl(w.Diagnosis)), a.Eye).GetProperty("answer").GetProperty("rating").GetInt32());
    }

    [Fact]
    public async Task TheGuardian_SeesWhichOfTheirChildrenHaveItemsToAnswer_AndAnsweringTellsNobody()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        using HttpClient mother = await MotherAsync(w.Ahmed, w.Student);
        Asked a = await SectionAsync(w);
        Guid brother = await RegisterAsync(w.Ahmed, Riyadh, "1800000002");
        Guid brothers = await StartAsync(w.Huda, brother);
        Guid focus = Id(ItemsOf(await PickAsync(w.Huda, brothers, w.Entries.Psychology))[0]);
        await SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/{brother}/parents",
            new { userId = await Factory.UserIdAsync("mother@masara.test"), link = new { relation = "Mother", hasAccess = true } }, HttpStatusCode.Created);
        Assert.Empty(await WaitingAsync(mother));

        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [a.Eye, a.Words, a.Name]));
        await ReadAsync(TryChooseAsync(w.Huda, brothers, [focus]));
        await DrainOutboxAsync();
        Factory.Console.Clear();
        int told = await MessagesAsync();

        // Counts only: nothing about a diagnosis.
        Assert.Equal("itemCount studentId", Fields((await ListAsync(mother, ToAnswer))[0]));
        Assert.Equal(new[] { (w.Student, 3), (brother, 1) }.Order(), (await WaitingAsync(mother)).Order());
        Assert.Equal([(w.Student, 3)], await WaitingAsync(guardian));

        // What one guardian answers no longer waits for the other. A note alone is an answer.
        await ReadAsync(TryAnswerAsync(guardian, w, [Said(a.Eye, rating: 5), Said(a.Name, note: "أحياناً.")]));
        Assert.Equal(new[] { (w.Student, 1), (brother, 1) }.Order(), (await WaitingAsync(mother)).Order());
        await ReadAsync(TryAnswerAsync(mother, w, [Said(a.Words, value: 1)]));
        Assert.Equal([(brother, 1)], await WaitingAsync(mother));
        await ReadAsync(TryAnswerAsync(guardian, w, [Said(a.Words)]));
        Assert.Equal([(w.Student, 1)], await WaitingAsync(guardian));

        await DrainOutboxAsync();
        Assert.Empty(Sent());
        Assert.Equal(told, await MessagesAsync());

        async Task<int> MessagesAsync()
        {
            int count = 0;
            foreach (HttpClient client in new[] { guardian, mother, w.Huda, w.Mohamed })
            {
                count += (await GetAsync(client, "/api/v1/notifications/me")).GetProperty("page").GetProperty("items").GetArrayLength();
            }

            return count;
        }
    }

    [Fact]
    public async Task WhenASupervisorAsksQuestions_TheGuardiansAreToldInTheApp_WithOnlyALinkOutsideIt_AndNotTheOneWhoAsked()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient father = await GuardianAsync(SalemsPhone);
        using HttpClient withoutAccess = await MotherAsync(w.Ahmed, w.Student, hasAccess: false);
        await SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/{w.Student}/parents",
            new { userId = await HudaIdAsync(), link = new { relation = "Mother", hasAccess = true } }, HttpStatusCode.Created);
        Asked a = await SectionAsync(w);
        await DrainOutboxAsync();
        Factory.Console.Clear();

        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [a.Eye, a.Words]));
        await DrainOutboxAsync();

        JsonElement told = Assert.Single(await ToldAsync(father, QuestionsKey));
        Assert.Equal("لديكم أسئلة من المدرسة عن \u2068سالم خالد محمد التجريبي\u2069. الإجابة عنها اختيارية.", Text(told, "bodyAr"));
        Assert.Equal("The school has questions for you about \u2068Salem Khaled Mohammed Test\u2069. Answering them is optional.", Text(told, "bodyEn"));
        Assert.Equal(($"/my-children/{w.Student}", "guardian"), (Text(told, "link"), Text(told, "portal")));
        AssertWithout(told, "EYE", "WORDS", "SPEECH", "Autism", "توحد", "تشخيص");
        string line = Assert.Single(Sent());
        Assert.Contains("Sms to +9665******01", line, StringComparison.Ordinal);
        Assert.EndsWith($"| مسارة | http://localhost:4200/my-children/{w.Student}", line.TrimEnd(), StringComparison.Ordinal);
        foreach (HttpClient other in new[] { w.Huda, withoutAccess, w.Layla, w.Mohamed, w.Ahmed })
        {
            Assert.Empty(await ToldAsync(other, QuestionsKey));
        }

        // Of what someone else asks she is told, as any guardian.
        await ReadAsync(TryChooseAsync(w.Layla, w.Diagnosis, [a.Eye, a.Words, a.Name]));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(w.Huda, QuestionsKey));
    }

    [Fact]
    public async Task TheGuardians_AreToldOnlyOfAQuestionThatIsNew_WithOneLinkADay()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Asked a = await SectionAsync(w);
        JsonElement psychology = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology);
        Guid focus = Id(ItemOf(psychology, w.Entries.Focus));
        await DrainOutboxAsync();
        Factory.Console.Clear();

        await AssertToldAfterAsync(1, a.Eye);
        await AssertToldAfterAsync(1, a.Eye);
        await AssertToldAfterAsync(2, a.Eye, a.Words);

        // Fewer, and none.
        await AssertToldAfterAsync(2, a.Words);
        await AssertToldAfterAsync(2);

        // Everything that is new is hidden, and then one that is not.
        await HideAsync(w.Huda, OfSection, a.Section);
        await AssertToldAfterAsync(2, a.Eye);
        await AssertToldAfterAsync(3, a.Eye, a.Name, focus);
        await HideAsync(w.Huda, OfDiagnosis, w.Diagnosis);
        await AssertToldAfterAsync(3, a.Eye, a.Name);
        await AssertToldAfterAsync(3, a.Eye, a.Name, focus);
        Assert.Single(Sent());

        async Task AssertToldAfterAsync(int times, params Guid[] choice)
        {
            await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, choice));
            await DrainOutboxAsync();
            Assert.Equal(times, (await ToldAsync(guardian, QuestionsKey)).Length);
        }
    }

    [Fact]
    public async Task ShowingAHiddenPart_TellsTheGuardiansOfItsQuestions_WhenTheySeeThemNow_AndNobodyAnsweredThem()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Asked a = await SectionAsync(w);
        Guid psychology = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology));
        await HideAsync(w.Huda, OfSection, a.Section);
        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [a.Eye, a.Words]));

        // A section without questions, and the diagnosis around the hidden section.
        await AssertToldAfterShowingAsync(0, OfSection, psychology);
        await AssertToldAfterShowingAsync(0, OfDiagnosis, w.Diagnosis);

        // The section while the diagnosis around it is hidden, and then the diagnosis.
        await HideAsync(w.Huda, OfDiagnosis, w.Diagnosis);
        await AssertToldAfterShowingAsync(0, OfSection, a.Section);
        await AssertToldAfterShowingAsync(1, OfDiagnosis, w.Diagnosis);
        await ReadAsync(TryAnswerAsync(guardian, w, [Said(a.Eye, rating: 4)]));
        await AssertToldAfterShowingAsync(2, OfSection, a.Section);
        await ReadAsync(TryAnswerAsync(guardian, w, [Said(a.Words, value: 12)]));
        await AssertToldAfterShowingAsync(2, OfSection, a.Section);
        await AssertToldAfterShowingAsync(2, OfDiagnosis, w.Diagnosis);

        // Nothing can be answered any more once it is closed.
        await ReadAsync(TryAnswerAsync(guardian, w, [Said(a.Words)]));
        await ReadAsync(TryCancelAsync(w.Huda, w.Diagnosis));
        await AssertToldAfterShowingAsync(2, OfSection, a.Section);

        async Task AssertToldAfterShowingAsync(int times, string part, Guid id)
        {
            await HideAsync(w.Huda, part, id);
            await HideAsync(w.Huda, part, id, isHidden: false);
            await DrainOutboxAsync();
            Assert.Equal(times, (await ToldAsync(guardian, QuestionsKey)).Length);
        }
    }

    [Fact]
    public async Task QuestionsThatAreGoneBeforeTheMessageIsDue_AreNotTold()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Asked a = await SectionAsync(w);

        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [a.Eye]));
        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, []));
        await AssertNotToldAsync();

        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [a.Eye]));
        await HideAsync(w.Huda, OfSection, a.Section);
        await AssertNotToldAsync();

        await HideAsync(w.Huda, OfSection, a.Section, isHidden: false);
        await ReadAsync(TryCancelAsync(w.Huda, w.Diagnosis));
        await AssertNotToldAsync();

        // Each time it was about to be told.
        Assert.Equal(3, await Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where type like '%GuardiansAskedQuestions%'"));

        async Task AssertNotToldAsync()
        {
            await DrainOutboxAsync();
            Assert.Empty(await ToldAsync(guardian, QuestionsKey));
        }
    }

    [Fact]
    public async Task Answering_IsAuditedWithWhoReallyActed_WithoutTheAnswerOrTheNote()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient mother = await MotherAsync(w.Ahmed, w.Student);
        Asked a = await SectionAsync(w);
        await ReadAsync(TryChooseAsync(w.Huda, w.Diagnosis, [a.Eye, a.Name]));

        await ReadAsync(TryAnswerAsync(mother, w, [Said(a.Eye, rating: 4, note: "SECRET-NOTE"), Said(a.Name, answer: "Yes")]));

        JsonElement[] entries = [.. (await AuditAsync(w.Ahmed, "ParentItem")).Where(e => Text(e, "action") == "Update")];
        Assert.Equal(new[] { a.Eye, a.Name }.Select(i => i.ToString()).Order(), entries.Select(e => Text(e, "entityId")!).Order());
        Assert.All(entries, e =>
        {
            Assert.Equal("mother@masara.test", Text(e, "userEmail"));
            AssertNow(e, "timestamp");
            Assert.DoesNotContain("SECRET", e.GetRawText(), StringComparison.Ordinal);
        });
        JsonElement values = entries.Single(e => Text(e, "entityId") == a.Eye.ToString()).GetProperty("newValues");
        Assert.Equal(("***", "***"), (values.GetProperty("Rating").ToString(), values.GetProperty("Note").ToString()));
    }

    private sealed record Asked(Guid Section, Guid Eye, Guid Words, Guid Name);

    /// <summary>Mohamed's section of Speech with its three items, none of them answered.</summary>
    private static async Task<Asked> SectionAsync(SectionWorld w)
    {
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        return new Asked(Id(section), Id(ItemOf(section, w.Entries.Eye)), Id(ItemOf(section, w.Entries.Words)), Id(ItemOf(section, w.Entries.Name)));
    }

    /// <summary>Neither the guardian nor the Supervisor changes anything any more.</summary>
    private static async Task AssertClosedAsync(SectionWorld w, HttpClient guardian, Guid item)
    {
        Assert.Empty(await ListAsync(guardian, AskedUrl(w.Student)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Closed, TryAnswerAsync(guardian, w, [Said(item, rating: 1)]));
        foreach (Guid[] choice in new[] { [], new[] { item } })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, Closed, TryChooseAsync(w.Huda, w.Diagnosis, choice));
        }
    }

    private static string ItemsUrl(Guid diagnosis) => $"{DiagnosisUrl(diagnosis)}/parent-items";

    private static string AskedUrl(Guid student) => $"{MyChild(student)}/parent-items";

    private static Task<HttpResponseMessage> TryChooseAsync(HttpClient client, Guid diagnosis, Guid[]? itemIds, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Put, ItemsUrl(diagnosis), new { itemIds }, version);

    private static Task<HttpResponseMessage> TryAnswerAsync(HttpClient client, SectionWorld w, object?[]? answers, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Put, $"{AskedUrl(w.Student)}/{w.Diagnosis}", new { answers }, version);

    /// <summary>What the guardian says about an item; nothing at all is "I do not know".</summary>
    private static object Said(Guid? itemId, object? rating = null, object? value = null, string? answer = null, string? note = null) =>
        new { itemId, rating, value, answer, note };

    private static Guid ItemId(JsonElement item) => item.GetProperty("itemId").GetGuid();

    private static JsonElement Of(JsonElement answer, Guid item) => ListOf(answer, "items").Single(i => ItemId(i) == item);

    private static async Task<(Guid Student, int Items)[]> WaitingAsync(HttpClient client) =>
        [.. (await ListAsync(client, ToAnswer)).Select(c => (c.GetProperty("studentId").GetGuid(), c.GetProperty("itemCount").GetInt32()))];
}
