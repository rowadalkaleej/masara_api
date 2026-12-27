using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Integration.Tests.Iep;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>
/// What the tests of the activity requests share: the people of the IEP tests, around Salem in Riyadh with an Active IEP. Huda is the
/// Supervisor in Riyadh and Omar the one in Jeddah, Layla is the Head Supervisor, Mohamed is on Salem's care team and Sara manages Riyadh.
/// The Father is the guardian Salem was registered with, the Aunt has access too, and the Mother has none.
/// </summary>
public abstract class ActivityRequestTestBase(ApiFactory factory) : IepSectionTestBase(factory)
{
    protected const string Conversations = "/api/v1/conversations";
    protected const string Requests = $"{Conversations}/activity-requests";
    protected const string Asked = "conversations.activity_request";
    protected const string Codes = "conversations.activity_requests";

    private const string AuntsPhone = "0505550602";
    private const string MothersPhone = "0505550603";

    /// <summary>Salem with an Active IEP. Its family role has SAYS with "Name things at dinner" in both languages, and LOOKS has the suggested
    /// family activity "Look at him", which the family role does not have.</summary>
    internal async Task<(SectionWorld World, JsonElement Iep)> AtHomeAsync()
    {
        SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        await GuardianOfAsync(w, "1000000602", AuntsPhone, "aunt@parents.test", "Aunt", hasAccess: true);
        Guid mother = await GuardianOfAsync(w, "1000000603", MothersPhone, "mother@parents.test", "Mother", hasAccess: false);

        // Another child, so that the Mother can sign in.
        Guid other = await RegisterAsync(w.Ahmed, Riyadh, "1800000009");
        await FamilyTests.AddGuardianAsync(w.Ahmed, other, new { userId = mother, link = new { relation = "Mother", hasAccess = true } });

        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        iep = await ReadAsync(TryPostAsync(w.Huda, iep, "family-role/practices", new
        {
            objectiveId = Id(ObjectiveNamed(iep, "SAYS")),
            instruction = new { ar = "سموا الأشياء على العشاء", en = "Name things at dinner" },
        }));
        iep = await TakeOutAsync(w, iep, "LOOKS");
        await DrainOutboxAsync();
        return (w, iep);
    }

    protected Task<HttpClient> FatherAsync() => GuardianAsync(SalemsPhone);

    protected Task<Guid> FatherIdAsync() => Factory.ScalarAsync<Guid>("select \"Id\" from identity.users where \"NormalizedPhone\" = '+966580000001'");

    protected Task<HttpClient> AuntAsync() => GuardianAsync(AuntsPhone);

    protected Task<HttpClient> MotherAsync() => GuardianAsync(MothersPhone);

    protected static Task<HttpResponseMessage> TryOfferAsync(HttpClient client, Guid student) => client.GetAsync(TestApi.Url($"{Requests}/offer?studentId={student}"));

    /// <summary>What is offered for the objective "Entry CODE".</summary>
    protected static JsonElement Offered(JsonElement offer, string code) =>
        offer.GetProperty("activities").EnumerateArray().Single(a => Text(a.GetProperty("objective"), "en") == $"Entry {code}");

    protected static Guid SourceOf(JsonElement offered) => offered.GetProperty("sourceId").GetGuid();

    protected static Task<HttpResponseMessage> TryOpenAsync(HttpClient client, Guid student, object[] activities, string? message = null, string title = "أنشطة الأسبوع") =>
        SendVersionedAsync(client, HttpMethod.Post, Requests, new { studentId = student, title, activities, message }, null);

    /// <summary>Huda asks for both activities, LOOKS first, as they are offered and without a date.</summary>
    internal static async Task<JsonElement> OpenBothAsync(SectionWorld w, string? message = null)
    {
        JsonElement offer = await ReadAsync(TryOfferAsync(w.Huda, w.Student));
        return await ReadAsync(
            TryOpenAsync(w.Huda, w.Student, [new { sourceId = SourceOf(Offered(offer, "LOOKS")) }, new { sourceId = SourceOf(Offered(offer, "SAYS")) }], message),
            HttpStatusCode.Created);
    }

    protected static Task<JsonElement> ReadRequestAsync(HttpClient client, Guid id) => GetAsync(client, $"{Conversations}/{id}");

    protected static JsonElement[] Activities(JsonElement conversation) =>
        [.. conversation.GetProperty("activityRequest").GetProperty("activities").EnumerateArray()];

    protected static JsonElement[] Lines(JsonElement conversation) => [.. conversation.GetProperty("lines").EnumerateArray()];

    protected static Task<HttpResponseMessage> TryDoneAsync(HttpClient client, Guid id, Guid activity, object? body = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{Conversations}/{id}/activities/{activity}/done", body ?? new { }, null);

    internal static Task<JsonElement> DoneWithPhotoAsync(
        HttpClient client, Guid id, Guid activity, string? note, TestFile[] files, HttpStatusCode expected = HttpStatusCode.Created, params (string, string?)[] others) =>
        ConversationTestBase.PostFormAsync(client, $"{Conversations}/{id}/activities/{activity}/done", [("note", note), .. others], files, expected);

    protected static Task<HttpResponseMessage> TryTakeOffAsync(HttpClient client, Guid id, Guid mark) =>
        client.PostAsync(TestApi.Url($"{Conversations}/{id}/done-marks/{mark}/remove"), null);

    protected static async Task TakeOffAsync(HttpClient client, Guid id, Guid mark) =>
        Assert.Equal(HttpStatusCode.NoContent, (await TryTakeOffAsync(client, id, mark)).StatusCode);

    protected static Task<HttpResponseMessage> TryOpenPhotoAsync(HttpClient client, JsonElement iep, Guid mark) =>
        client.GetAsync(TestApi.Url($"{IepUrl(Id(iep))}/family-role/done-marks/{mark}/photo"));

    protected static JsonElement[] DoneMarks(JsonElement iep) => [.. SectionOf(iep, "familyRole").GetProperty("doneMarks").EnumerateArray()];

    protected static async Task<JsonElement[]> ToDoAsync(HttpClient client) => [.. (await GetAsync(client, $"{Requests}/to-do")).EnumerateArray()];

    /// <summary>The family role came on the IEP with the suggested activity filled in: this takes it out again.</summary>
    private static async Task<JsonElement> TakeOutAsync(SectionWorld w, JsonElement iep, string code) =>
        await ReadAsync(TryDeleteAsync(w.Huda, iep, $"family-role/practices/{Id(Practices(iep).Single(p =>
            Text(p.GetProperty("objective").GetProperty("performance"), "en") == $"Entry {code}"))}"));

    private static async Task<Guid> GuardianOfAsync(SectionWorld w, string nationalId, string phone, string email, string relation, bool hasAccess) =>
        (await FamilyTests.AddGuardianAsync(w.Ahmed, w.Student, new { parent = FamilyTests.Father(nationalId, phone, email), link = new { relation, hasAccess } }))
            .GetProperty("userId").GetGuid();
}
