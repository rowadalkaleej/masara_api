using System.Text.Json;
using System.Text.Json.Nodes;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>What the tests of the optional sections share. On the standard template all four are hidden.</summary>
public abstract class IepSectionTestBase(ApiFactory factory) : IepServiceTestBase(factory)
{
    /// <summary>Two objectives that the Draft takes over by itself: LOOKS, a rating with the family activity "Look at him", and SAYS, a
    /// quantity without one.</summary>
    internal static async Task<Guid> TwoObjectivesAsync(SectionWorld w)
    {
        Guid goal = await GoalAsync(w);
        await ObjectiveAsync(w, "LOOKS", goal, [w.Entries.Eye], a =>
            a["suggestedFamilyActivity"] = new JsonObject { ["ar"] = "انظروا إليه", ["en"] = "Look at him" });
        await ObjectiveAsync(w, "SAYS", goal, [w.Entries.Words], a => a["measurementType"] = "Quantity");
        return goal;
    }

    internal static Task<Guid> StrategyAsync(SectionWorld w, string code) => EntryAsync(w, "teaching-strategies", code);

    protected static Task<HttpResponseMessage> TryAddSectionAsync(HttpClient client, JsonElement iep, string section, uint? version = null) =>
        TryPostAsync(client, iep, "sections", new { section }, version);

    /// <summary><c>behaviourPlan</c>, <c>transitionPlan</c>, <c>familyRole</c> or <c>consultation</c>.</summary>
    protected static JsonElement SectionOf(JsonElement iep, string name) => iep.GetProperty("sections").GetProperty(name);

    protected static bool IsShown(JsonElement iep, string name) => Is(SectionOf(iep, name).GetProperty("section"), "isShown");

    protected static bool HasEntry(JsonElement iep, string name) => Is(SectionOf(iep, name).GetProperty("section"), "hasEntry");

    protected static JsonElement[] Practices(JsonElement iep) => [.. SectionOf(iep, "familyRole").GetProperty("practices").EnumerateArray()];

    /// <summary>Each objective to practise, with its instruction in English and whether the catalog filled it in.</summary>
    protected static (string? Objective, string? Instruction, bool IsPrefilled)[] PracticedIn(JsonElement iep) =>
    [
        .. Practices(iep).Select(p => (
            Text(p.GetProperty("objective").GetProperty("performance"), "en"), Text(p.GetProperty("instruction"), "en"), Is(p, "isPrefilled"))),
    ];

    protected static object Practice(Guid objectiveId, string en) => new { objectiveId, instruction = new { ar = (string?)null, en } };

    /// <summary>How many times the module told other modules that this section changed.</summary>
    protected Task<long> SectionEventsAsync(string section) => Factory.ScalarAsync<long>(
        "select count(*) from shared.outbox_messages where type like 'Iep.Contracts.Ieps.IepSectionChanged,%' and content::text like @section",
        ("section", $"%\"{section}\"%"));
}
