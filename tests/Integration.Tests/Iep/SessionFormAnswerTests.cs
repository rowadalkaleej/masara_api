using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 90: the questions of the session forms in each session, who answers them, and what an answer is needed for.</summary>
public sealed class SessionFormAnswerTests(ApiFactory factory) : SessionFileTestBase(factory)
{
    [Fact]
    public async Task EachSession_AsksWhatTheFormsOfTheIepAsk_AndStartsWithoutAnAnswer()
    {
        using Recording r = await AskedAsync();

        foreach (JsonElement session in r.Sessions)
        {
            JsonElement[] asked = QuestionsIn(await ReadSessionAsync(r.Rami, session));
            Assert.Equal(
                [(Slept, "BeforeSession", true), (Mood, "BeforeSession", false), (Liked, "DuringOrAfterSession", true), (Tired, "DuringOrAfterSession", false)],
                asked.Select(q => (Text(q.GetProperty("text"), "en")!, Text(q, "timing")!, Is(q, "isRequired"))));
            Assert.Equal($"سؤال: {Slept}", Text(asked[0].GetProperty("text"), "ar"));
        }

        JsonElement started = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));

        Assert.Equal("Draft", Text(started, "status"));
        Assert.Equal([$"{Slept}=!", $"{Mood}=", $"{Liked}=!", $"{Tired}="], AnswersIn(started));
        Assert.Equal(["Result", "Answer", "File"], MissingIn(started));

        // A form that is taken off the IEP is no longer asked, and one of another IEP never was.
        JsonElement iep = await OnlyIepAsync(r.Huda, r.World.Student);
        await ReadAsync(TryDeleteAsync(r.Huda, iep, $"session-forms/{Id(Assert.Single(iep.GetProperty("sessionForms").EnumerateArray().ToArray()))}"));
        Assert.Empty(QuestionsIn(await ReadSessionAsync(r.Mohamed, r.Sessions[1])));
    }

    [Fact]
    public async Task WhoRecordsIt_SavesChangesAndClearsAnswers_AsLongAsItIsNotComplete_AndNobodyElseDoes()
    {
        using Recording r = await AskedAsync();
        JsonElement session = await ReadSessionAsync(r.Mohamed, r.Sessions[0]);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sessions.not_started", TryRecordAsync(r.Mohamed, session, Answered(session, [(Slept, "نعم")])));
        await ReadAsync(TryStartAsync(r.Mohamed, session));

        JsonElement saved = await ReadAsync(TryRecordAsync(r.Mohamed, session, Answered(session, [(Slept, " نعم "), (Mood, "هادئ")])));
        Assert.Equal([$"{Slept}=نعم", $"{Mood}=هادئ", $"{Liked}=!", $"{Tired}="], AnswersIn(saved));

        // One that the page leaves out stays, and a blank one is cleared.
        saved = await ReadAsync(TryRecordAsync(r.Mohamed, session, Answered(session, [(Mood, " "), (Tired, "بعد ربع ساعة")])));
        Assert.Equal([$"{Slept}=نعم", $"{Mood}=", $"{Liked}=!", $"{Tired}=بعد ربع ساعة"], AnswersIn(saved));
        Assert.Equal(AnswersIn(saved), AnswersIn(await ReadAsync(TryRecordAsync(r.Mohamed, session, Record()))));

        await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, TryRecordAsync(r.Rami, session, Answered(session, [(Mood, "سعيد")])));
        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryRecordAsync(r.World.Omar, session, Answered(session, [(Mood, "سعيد")])));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.session_answers.question_not_found", TryRecordAsync(
            r.Mohamed, session, new { results = Array.Empty<object>(), answers = new[] { new { questionId = Guid.CreateVersion7(), answer = "نعم" } } }));
        await AssertInvalidAsync(TryRecordAsync(r.Mohamed, session, Answered(session, [(Mood, new string('س', 2001))])), "record.answers[0].answer");

        // Incomplete, and by a Supervisor.
        await ReadAsync(TrySignSessionAsync(r.Mohamed, session, Record(Score(Own(r.Iep, Looks), 5)), finishLater: true));
        saved = await ReadAsync(TryRecordAsync(r.Huda, session, Answered(session, [(Liked, "الكرة")])));
        Assert.Equal(("Incomplete", $"{Liked}=الكرة"), (Text(saved, "status"), AnswersIn(saved)[2]));

        // Complete: they stay, also with a reason. As they are they can be sent.
        await AddFileAsync(r.Mohamed, session, "Audio");
        await ReadAsync(TryCompleteSessionAsync(r.Mohamed, session, Record()));
        await AssertRefusedAsync(HttpStatusCode.Conflict, IsComplete, TryRecordAsync(r.Mohamed, session, Answered(session, [(Liked, "الدمية")])));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.session_answers.complete", TryChangeSessionAsync(r.Huda, session, Answered(session, [(Liked, "الدمية")])));
        await ReadAsync(TryChangeSessionAsync(r.Huda, session, Answered(session, [(Liked, "الكرة")], Score(Own(r.Iep, Looks), 6))));
        Assert.Equal([$"{Slept}=نعم", $"{Liked}=الكرة", $"{Tired}=بعد ربع ساعة"], AnswersIn(await ReadSessionAsync(r.Rami, session)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ARequiredQuestionWithoutAnAnswer_IsNamed_AndKeepsTheSessionIncomplete()
    {
        using Recording r = await AskedAsync();
        JsonElement session = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await AddFileAsync(r.Mohamed, session, "Audio");
        object result = Score(Own(r.Iep, Looks), 5);

        JsonElement refused = await ReadAsync(TrySignSessionAsync(r.Mohamed, session, Answered(session, [(Liked, "الكرة")], result)), HttpStatusCode.Conflict);

        Assert.Equal((MissingCode, "Answer"), (Text(refused, "code"), Assert.Single(MissingIn(refused))));
        JsonElement question = Assert.Single(refused.GetProperty("questions").EnumerateArray().ToArray());
        Assert.Equal((Id(QuestionIn(session, Slept)), Slept), (Id(question), Text(question.GetProperty("text"), "en")));
        Assert.Equal([$"{Slept}=!", $"{Mood}=", $"{Liked}=!", $"{Tired}="], AnswersIn(await ReadSessionAsync(r.Mohamed, session)));

        JsonElement signed = await ReadAsync(TrySignSessionAsync(r.Mohamed, session, Answered(session, [(Liked, "الكرة")], result), finishLater: true));
        Assert.Equal(("Incomplete", "Answer"), (Text(signed, "status"), Assert.Single(MissingIn(signed))));
        JsonElement listed = Assert.Single(await ItemsAsync(r.Mohamed, NeedingAction));
        Assert.Equal(["Answer"], MissingIn(listed));

        // The answer alone completes nothing.
        JsonElement answered = await ReadAsync(TryRecordAsync(r.Mohamed, session, Answered(session, [(Slept, "نعم")])));
        Assert.Equal("Incomplete", Text(answered, "status"));
        Assert.Empty(MissingIn(answered));
        Assert.Equal("Complete", Text(await ReadAsync(TryCompleteSessionAsync(r.Mohamed, session, Record())), "status"));
    }

    /// <summary>All required answers and files, an objective and the minutes.</summary>
    [Fact]
    public async Task WithAllThatIsRequired_TheSignatureCompletesIt()
    {
        using Recording r = await AskedAsync();
        JsonElement session = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await AddFileAsync(r.Mohamed, session, "Audio");

        JsonElement signed = await ReadAsync(TrySignSessionAsync(
            r.Mohamed, session, Answered(session, [(Slept, "نعم"), (Liked, "الكرة")], Score(Own(r.Iep, Looks), 5))));

        Assert.Equal("Complete", Text(signed, "status"));
        Assert.Empty(MissingIn(signed));
    }

    [Fact]
    public async Task AnAnswer_KeepsTheQuestionAsItWasAsked_AndACompleteSessionIsNotHeldToALaterForm()
    {
        using Recording r = await AskedAsync();
        JsonElement complete = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await AddFileAsync(r.Mohamed, complete, "Audio");
        await ReadAsync(TrySignSessionAsync(r.Mohamed, complete, Answered(complete, [(Slept, "نعم"), (Liked, "الكرة")], Score(Own(r.Iep, Looks), 5))));
        JsonElement draft = await StartAndLeaveAsync(r.Mohamed, r.Sessions[1]);
        await ReadAsync(TryRecordAsync(r.Mohamed, draft, Answered(draft, [(Slept, "لا")])));

        Guid form = (await OnlyIepAsync(r.Huda, r.World.Student)).GetProperty("sessionForms")[0].GetProperty("sessionForm").GetProperty("id").GetGuid();
        await EditEntryAsync(r.World, $"{Catalog}/session-forms/{form}", a =>
        {
            JsonArray questions = a["questions"]!.AsArray();
            questions[0]!["text"]!["en"] = "Another wording?";
            questions.Add(new JsonObject { ["text"] = new JsonObject { ["ar"] = "جديد", ["en"] = "New" }, ["timing"] = "BeforeSession", ["required"] = true });
        });
        await r.World.Layla.PublishSessionFormAsync(form, reachesActiveIeps: true);

        JsonElement read = await ReadSessionAsync(r.Huda, complete);
        Assert.Equal(("Complete", 0), (Text(read, "status"), MissingIn(read).Length));
        Assert.Equal([$"{Slept}=نعم", $"{Liked}=الكرة"], AnswersIn(read));
        Assert.Equal([$"{Slept}=لا", $"{Mood}=", $"{Liked}=!", $"{Tired}=", "New=!"], AnswersIn(await ReadSessionAsync(r.Mohamed, draft)));
        Assert.Equal("Another wording?", Text(QuestionsIn(await ReadSessionAsync(r.Mohamed, r.Sessions[2]))[0].GetProperty("text"), "en"));
    }

    [Fact]
    public async Task AnAnswerOrAFile_KeepsTheStartFromBeingUndone_UntilItIsGone()
    {
        using Recording r = await AskedAsync();
        JsonElement session = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TryRecordAsync(r.Mohamed, session, Answered(session, [(Mood, "هادئ")])));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sessions.has_record", TryUndoAsync(r.Mohamed, session));
        await ReadAsync(TryRecordAsync(r.Mohamed, session, Answered(session, [(Mood, null)])));

        JsonElement withFile = await AddFileAsync(r.Mohamed, session, "Photo");
        Assert.False(Is(withFile, "canUndoStart"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sessions.has_record", TryUndoAsync(r.Mohamed, session));

        Assert.True(Is(await ReadAsync(TryRemoveFileAsync(r.Mohamed, session, FilesIn(withFile)[0])), "canUndoStart"));
        Assert.Equal("Planned", Text(await ReadAsync(TryUndoAsync(r.Mohamed, session)), "status"));
    }

    [Fact]
    public async Task OfADraft_OnlyWhoRecordsItAndTheSupervisors_ReadTheAnswersAndTheFiles()
    {
        using Recording r = await AskedAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement session = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        JsonElement file = FilesIn(await AddFileAsync(r.Mohamed, session, "Photo"))[0];
        await ReadAsync(TryRecordAsync(r.Mohamed, session, Answered(session, [(Slept, "SECRET-ANSWER")])));

        foreach (HttpClient reader in new[] { r.Rami, sara, r.World.Ahmed })
        {
            JsonElement read = await ReadSessionAsync(reader, session);
            Assert.All(["questions", "requiredFiles", "files", "fileRemovals"], list => Assert.Equal(0, read.GetProperty(list).GetArrayLength()));
            Assert.False(Is(read, "canAddFile") || Is(read, "canRequireFile"));
            await AssertGoneAsync(reader, session, file);
            string history = string.Concat((await HistoryAsync(reader, r.Iep)).Select(l => l.GetRawText()));
            Assert.All(["SECRET", "Photo"], hidden => Assert.DoesNotContain(hidden, read.GetRawText() + history, StringComparison.Ordinal));
        }

        foreach (HttpClient recorder in new[] { r.Mohamed, r.Huda, r.World.Layla })
        {
            JsonElement read = await ReadSessionAsync(recorder, session);
            Assert.Equal(($"{Slept}=SECRET-ANSWER", "Photo"), (AnswersIn(read)[0], Assert.Single(FileKindsIn(read))));
            Assert.Equal(HttpStatusCode.OK, (await TryOpenFileAsync(recorder, session, file)).StatusCode);
        }
    }
}
