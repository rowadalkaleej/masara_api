using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>What the tests of recording a session share. The Active IEP of <see cref="SessionTestBase"/> has an objective of each measurement type that
/// Mohamed is responsible for, and one of Rami, a teacher on the care team. Mohamed gives the four sessions.</summary>
public abstract class SessionRecordTestBase(ApiFactory factory) : SessionTestBase(factory)
{
    protected const string SessionNotYours ="iep.sessions.not_yours";
    protected const string MissingCode = "iep.sessions.missing";
    protected const string IsComplete = "iep.sessions.complete";
    protected const string NeedingAction = "/api/v1/iep/sessions/mine/needing-action";

    /// <summary>The performances: a rating, a quantity in words, a percent with 10 trials planned, and the rating of Rami.</summary>
    protected const string Looks = "Looks up";
    protected const string Says = "Says words";
    protected const string Answers = "Answers questions";
    protected const string Shares = "Shares a toy";

    internal async Task<Recording> RecordingAsync()
    {
        SectionWorld w = await TuesdayAsync();
        HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await JoinCareTeamAsync(w.World, "rami@masara.test");
        JsonElement iep = await DraftAsync(w);
        iep = await ObjectiveOfAsync(w, w.Mohamed, iep, Looks);
        iep = await ObjectiveOfAsync(w, w.Mohamed, iep, Says);
        iep = await ObjectiveOfAsync(w, w.Mohamed, iep, Answers);
        iep = await ObjectiveOfAsync(w, rami, iep, Shares);
        await ReadAsync(TryEditObjectiveAsync(w.Huda, iep, Own(iep, Says), v =>
        {
            (v["measurementType"], v["target"], v["direction"]) = ("Quantity", 12.5, "HigherIsBetter");
            v["unit"] = new JsonObject { ["ar"] = "كلمة", ["en"] = "words" };
        }));
        await ReadAsync(TryEditObjectiveAsync(w.Huda, iep, Own(iep, Answers), v => (v["measurementType"], v["target"], v["trials"]) = ("PercentCorrect", 80, 10)));
        iep = await ActivateSpeechAsync(w, iep);
        JsonElement service = Assert.Single(SessionServices(iep));
        return new Recording(w, rami, ramiId, iep, service, await SessionsOfAsync(w.Huda, iep, service));
    }

    /// <summary>The same with an IEP that runs until the end of March, so that weeks can pass in it.</summary>
    internal async Task<Recording> LongRecordingAsync()
    {
        Recording r = await RecordingAsync();
        await ReadAsync(TryMoveEndAsync(r.Huda, r.Iep, "2030-03-31"));
        return r;
    }

    /// <summary>The IEP with an approved objective with this performance. Who writes it is responsible for it, and for one of a Supervisor nobody
    /// is.</summary>
    internal static async Task<JsonElement> ObjectiveOfAsync(SectionWorld w, HttpClient author, JsonElement iep, string performance)
    {
        iep = await PendingOfAsync(w, author, iep, performance);
        return await ReadAsync(TryApproveObjectiveAsync(w.Huda, iep, Own(iep, performance)));
    }

    /// <summary>The same while it still waits for a Supervisor.</summary>
    internal static async Task<JsonElement> PendingOfAsync(SectionWorld w, HttpClient author, JsonElement iep, string performance) =>
        await ReadAsync(TryWriteForAsync(author, iep, new
        {
            wording = Words(new { ar = $"هدف {performance}", en = performance }), pointIds = Array.Empty<Guid>(), domainId = await DomainAsync(w),
        }));

    /// <summary>A quantity.</summary>
    protected static object Count(JsonElement objective, decimal quantity, string? helpGiven = null) => new { objectiveId = Id(objective), quantity, helpGiven };

    /// <summary>What clears the result of the objective.</summary>
    protected static object Blank(JsonElement objective) => new { objectiveId = Id(objective) };

    /// <summary>Correct answers and attempts.</summary>
    protected static object Percent(JsonElement objective, int correct, int attempts, string? helpGiven = null) =>
        new { objectiveId = Id(objective), correct, attempts, helpGiven };

    /// <summary>What the cards of the board say, by performance: "Looks up:7", with "-" for one without a result and "!" for one that the caller does not
    /// record now.</summary>
    protected static string BoardOf(JsonElement session) => string.Join(", ", session.GetProperty("board").EnumerateArray()
        .Select(o => $"{NameOfCard(o)}:{ResultOn(o)}{(Is(o, "canRecord") ? "" : "!")}").Order(StringComparer.Ordinal));

    protected static JsonElement Card(JsonElement session, string performance) =>
        session.GetProperty("board").EnumerateArray().Single(o => NameOfCard(o) == performance);

    protected static string[] MissingIn(JsonElement of) => Strings(of, "missing");

    protected static string[] KindsOf(JsonElement[] history, int newest) => [.. history.Take(newest).Select(h => Text(h, "kind")!)];

    /// <summary>The session once Mohamed started it and signed it with a score of 5 for Looks: it is Complete.</summary>
    internal static async Task<JsonElement> CompleteAsync(Recording r, int index)
    {
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[index]));
        return await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[index], Record(Score(Own(r.Iep, Looks), 5))));
    }

    /// <summary>The Complete session with a change that Mohamed proposed: another score for Looks.</summary>
    internal static async Task<JsonElement> ProposeAsync(Recording r, int index, int score = 8)
    {
        JsonElement session = await CompleteAsync(r, index);
        return await ReadAsync(TryChangeSessionAsync(r.Mohamed, session, Record(Score(Own(r.Iep, Looks), score))));
    }

    /// <summary>One session for each of these results, from the first one on, that this person started and signed: all are Complete and were held on the first
    /// day, so they count in the order of their numbers.</summary>
    internal static async Task HoldEachAsync(HttpClient client, IEnumerable<JsonElement> sessions, params object[] results)
    {
        foreach ((JsonElement session, object result) in sessions.Zip(results))
        {
            await ReadAsync(TryStartAsync(client, session));
            await ReadAsync(TrySignSessionAsync(client, session, Record(result)));
        }
    }

    /// <summary>The sessions once the service has as many. The first four are those of the recording.</summary>
    internal static async Task<JsonElement[]> SessionsAsync(Recording r, int total)
    {
        await ReadAsync(TryTotalAsync(r.Huda, r.Iep, r.Service, total));
        return await SessionsOfAsync(r.Huda, r.Iep, r.Service);
    }

    /// <summary>The IEP once Huda gave the objective another baseline, target, mastery rule or minimum of attempts, as far as they are given.</summary>
    internal static async Task<JsonElement> MeasureAsync(
        Recording r, string performance, decimal? baseline = null, decimal? target = null, (int Sessions, bool Consecutive)? rule = null, int? minimumAttempts = null)
    {
        JsonElement iep = await OnlyIepAsync(r.Huda, r.World.Student);
        if (baseline is { } value)
        {
            iep = await ReadAsync(TryCorrectBaselineAsync(r.Huda, iep, Own(iep, performance), value, Today));
        }

        return await ReadAsync(TryEditObjectiveAsync(r.Huda, iep, Own(iep, performance), v =>
        {
            v["target"] = target ?? v["target"]!.GetValue<decimal>();
            v["minimumAttempts"] = minimumAttempts ?? v["minimumAttempts"]?.GetValue<int>();
            if (rule is { } next)
            {
                v["masteryRule"] = new JsonObject { ["sessions"] = next.Sessions, ["consecutive"] = next.Consecutive };
            }
        }));
    }

    /// <summary>Where the objective stands for this reader now: "InProgress 50% of 3, 8", with "-" for what there is none of.</summary>
    internal static async Task<string> StandingAsync(HttpClient client, Recording r, string performance)
    {
        JsonElement objective = Own(await OnlyIepAsync(client, r.World.Student), performance);
        JsonElement progress = objective.GetProperty("progress");
        string latest = IsNull(progress, "latest") ? "-" : InText(NumberOf(progress.GetProperty("latest"), "value"));
        return $"{Text(objective, "status")} {InText(NumberOf(progress, "percent"))}% of {Number(progress, "basedOn")}, {latest}";
    }

    /// <summary>"12.5%, 1 of 3 mastered".</summary>
    protected static string AverageOf(JsonElement progress) =>
        $"{InText(NumberOf(progress, "percent"))}%, {Number(progress, "mastered")} of {Number(progress, "of")} mastered";

    private static string InText(decimal? number) => number?.ToString("0.###", CultureInfo.InvariantCulture) ?? "-";

    /// <summary>What a card of the board says: "5", or "-" without a result.</summary>
    protected static string ResultOf(JsonElement session, string performance) => ResultOn(Card(session, performance));

    /// <summary>The IEP once Huda marked the objective as Mastered, whatever its sessions say. Its follow-up check is after the end of the IEP.</summary>
    internal static Task<JsonElement> MasterAsync(Recording r, string performance) =>
        ReadAsync(TryMasterAsync(r.Huda, r.Iep, Own(r.Iep, performance), "يتقن المهارة في البيت."));

    private static string NameOfCard(JsonElement card) => Text(card.GetProperty("performance"), "en")!;

    private static string ResultOn(JsonElement card) =>
        card.GetProperty("result") is not { ValueKind: JsonValueKind.Object } r ? "-"
        : Number(r, "score") is { } score ? $"{score}"
        : Number(r, "attempts") is { } attempts ? $"{Number(r, "correct")}/{attempts}"
        : NumberOf(r, "quantity")!.Value.ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>Salem's Active IEP with what is recorded in it. Dispose it to close the clients.</summary>
internal sealed record Recording(SectionWorld World, HttpClient Rami, Guid RamiId, JsonElement Iep, JsonElement Service, JsonElement[] Sessions) : IDisposable
{
    public HttpClient Mohamed => World.Mohamed;

    public HttpClient Huda => World.Huda;

    public void Dispose()
    {
        Rami.Dispose();
        World.Dispose();
    }
}
