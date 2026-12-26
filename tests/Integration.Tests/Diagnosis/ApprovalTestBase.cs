using System.Net;
using System.Text.Json;

namespace Integration.Tests.Diagnosis;

/// <summary>What the tests of an approval share: Mohamed signed the section of Speech, so Salem's diagnosis is Submitted. EYE
/// (6), NAME (No) and WORDS (19 of 20) are weak points.</summary>
public abstract class ApprovalTestBase(ApiFactory factory) : SectionTestBase(factory)
{
    protected const string NotSubmitted = "diagnosis.educational_diagnoses.not_submitted";
    protected const string DiagnosisSupervisorOnly = "diagnosis.educational_diagnoses.supervisor_only";
    protected const string DiagnosisNotFound = "diagnosis.educational_diagnoses.not_found";

    /// <summary>Proposed: NAME first for the IEP, then EYE to monitor with an internal note, and no action on WORDS.</summary>
    internal static async Task<Submitted> SubmitAsync(SectionWorld w)
    {
        JsonElement section = await ThreeWeakPointsAsync(w);
        (Guid eye, Guid words, Guid name) = (Id(ItemOf(section, w.Entries.Eye)), Id(ItemOf(section, w.Entries.Words)), Id(ItemOf(section, w.Entries.Name)));
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), observations: "SECRET-OBSERVATION", strengths: "يحب الموسيقى.", needs: "جلسات نطق.",
            note: "SECRET-SECTION-NOTE", isNoteInternal: true));
        await ReadAsync(TrySignWithAsync(w.Mohamed, Id(section),
        [
            Propose(eye, "Monitor", 2, "SECRET-PROPOSAL", isNoteInternal: true), Propose(words, "NoAction", 3), Propose(name, "AddToIep", 1, "يبدأ باسمه."),
        ]));
        return new Submitted(w, Id(section), eye, words, name);
    }

    protected static Task<HttpResponseMessage> TryReviewAsync(HttpClient client, Guid diagnosis) => client.GetAsync(TestApi.Url($"{DiagnosisUrl(diagnosis)}/review"));

    protected static Task<JsonElement> ReviewAsync(HttpClient client, Guid diagnosis) => ReadAsync(TryReviewAsync(client, diagnosis));

    /// <summary>Approves the version the diagnosis has now.</summary>
    protected static async Task<HttpResponseMessage> TryApproveAsync(HttpClient client, Guid diagnosis, object body, uint? version = null) =>
        await SendVersionedAsync(client, HttpMethod.Post, $"{DiagnosisUrl(diagnosis)}/approve", body, version ?? await VersionOfAsync(diagnosis, client));

    /// <summary>The body of an approval. What is left out is not sent as something else.</summary>
    protected static object Approval(
        Guid? categoryId, object?[]? decisions, string? outcome = "Eligible", string? degree = null, string? recommendations = null, string? reviewDate = null) =>
        new { categoryId, degree, recommendations, outcome, reviewDate, decisions };

    /// <summary>Huda approves with NAME for the IEP, EYE monitored and nothing done on WORDS.</summary>
    internal static Task<JsonElement> ApproveAsync(Submitted s, string outcome = "Eligible", string? reviewDate = null, string? degree = null) =>
        ReadAsync(TryApproveAsync(s.W.Huda, s.W.Diagnosis, Approval(s.W.World.Catalog.Developmental, s.Decisions, outcome, degree, reviewDate: reviewDate)));

    /// <summary>Approves a diagnosis whose one section has no answers, so that nothing is decided in it.</summary>
    internal static async Task ApproveEmptyAsync(SectionWorld w, Guid diagnosis, Guid category, string outcome = "Eligible", string? reviewDate = null)
    {
        JsonElement section = await PickAsync(w.Huda, diagnosis, w.Entries.Psychology);
        await ReadAsync(TrySignAsync(w.Huda, Id(section)));
        await ReadAsync(TryApproveAsync(w.Huda, diagnosis, Approval(category, [], outcome, reviewDate: reviewDate)));
    }

    /// <summary>Signs the sections a re-diagnosis started with, unanswered, and approves it.</summary>
    internal static async Task ApproveAgainAsync(HttpClient supervisor, Guid diagnosis, Guid category, string outcome = "Eligible")
    {
        foreach (JsonElement section in SectionsOf(await GetAsync(supervisor, DiagnosisUrl(diagnosis))).Where(s => Text(s, "state") != "Signed"))
        {
            await ReadAsync(TrySignAsync(supervisor, Id(section)));
        }

        await ReadAsync(TryApproveAsync(supervisor, diagnosis, Approval(category, [], outcome)));
    }

    /// <summary>Layla gives the ratings 4 to 6, "Partial help" from the first start, another meaning in the catalog.</summary>
    internal static async Task RewordAsync(SectionWorld w, string nameEn)
    {
        JsonElement meaning = From4(await GetAsync(w.Layla, $"{Catalog}/rating-scale"), "meanings");
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/rating-meanings/{Id(meaning)}", new { nameAr = $"عبارة {nameEn}", nameEn }, HttpStatusCode.OK);
    }

    /// <summary>What the ratings 4 to 6 mean there.</summary>
    protected static string? WordingOf(JsonElement read, string property = "ratingMeanings") => Text(From4(read, property), "nameEn");

    private static JsonElement From4(JsonElement read, string property) =>
        read.GetProperty(property).EnumerateArray().Single(m => m.GetProperty("from").GetInt32() == 4);

    /// <summary>The version a reader sees; one who cannot read it sends one that does not matter.</summary>
    private static async Task<uint> VersionOfAsync(Guid diagnosis, HttpClient client)
    {
        HttpResponseMessage response = await client.GetAsync(TestApi.Url(DiagnosisUrl(diagnosis)));
        return response.StatusCode == HttpStatusCode.OK ? Version(await response.ReadAsync<JsonElement>()) : 1;
    }
}

/// <summary>A Submitted diagnosis with the items of its section.</summary>
internal sealed record Submitted(SectionWorld W, Guid Section, Guid Eye, Guid Words, Guid Name)
{
    /// <summary>One for each item, as they were proposed.</summary>
    public object[] Decisions =>
    [
        new { itemId = Name, decision = "AddToIep", priority = 1, note = (string?)null, isNoteInternal = false },
        new { itemId = Eye, decision = "Monitor", priority = 2, note = (string?)null, isNoteInternal = false },
        new { itemId = Words, decision = "NoAction", priority = (int?)null, note = (string?)null, isNoteInternal = false },
    ];
}
