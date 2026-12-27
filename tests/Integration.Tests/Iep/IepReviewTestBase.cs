using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>What the tests of the reviews and of their reminder share.</summary>
public abstract class IepReviewTestBase(ApiFactory factory) : ClassTestBase(factory)
{
    /// <summary>The Active IEP with a goal of COM, from the diagnosis, and one of MOT.</summary>
    /// <param name="draft">Null for a new one.</param>
    internal async Task<JsonElement> TwoGoalsAsync(SectionWorld w, JsonElement? draft = null) =>
        await ActivateAsync(w, await AddGoalAsync(w, draft ?? await DraftAsync(w)));

    /// <summary>The goal of MOT, with an objective of Mohamed's that Huda approved.</summary>
    internal static async Task<JsonElement> AddGoalAsync(SectionWorld w, JsonElement iep)
    {
        Guid motor = await EntryAsync(w, "domains", "MOT");
        iep = await ReadAsync(TryWriteForAsync(
            w.Mohamed, iep, new { wording = Words(new { ar = "يقفز", en = "Jumps" }), pointIds = Array.Empty<Guid>(), domainId = motor }));
        return await ReadAsync(TryApproveObjectiveAsync(w.Huda, iep, Own(iep, "Jumps")));
    }

    /// <summary>In the order in which the IEP shows them.</summary>
    protected static Guid[] GoalsOf(JsonElement iep) => [.. Services(iep, "academicServices").Concat(Services(iep)).Select(Id)];

    /// <summary>A review with a decision for each goal of the IEP.</summary>
    /// <param name="decisions">In the order of the goals; <c>Continue</c> for each when none are given.</param>
    protected static object Review(JsonElement iep, string reviewedOn, string recommendations = "نواصل", params string[] decisions) => new
    {
        reviewedOn,
        recommendations,
        decisions = GoalsOf(iep).Select((g, i) => new { goalId = g, decision = decisions.Length > 0 ? decisions[i] : "Continue" }),
    };

    protected static JsonElement[] ReviewsOf(JsonElement iep) => [.. iep.GetProperty("reviews").GetProperty("items").EnumerateArray()];

    /// <summary>Of the latest one.</summary>
    protected static string UrlOfReview(JsonElement iep) => $"reviews/{Id(ReviewsOf(iep)[0])}";
}
