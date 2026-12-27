using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>What the tests of the services share: Layla puts services in the catalog, and Huda puts them on the Draft IEP of Salem.
/// Mohamed, a specialist, is on the care team, and is responsible for the objectives of what he signed.</summary>
public abstract class IepServiceTestBase(ApiFactory factory) : IepTestBase(factory)
{
    protected const string IepSupervisorOnly = "iep.ieps.supervisor_only";
    protected const string NotOpenIep = "iep.ieps.not_open";
    protected const string ServiceEditedKey = "iep.edited";

    // ---- the catalog, by Layla

    /// <summary>An entry of the Services list, linked to autism, which Salem has.</summary>
    /// <param name="sessionMinutes">Null, like <paramref name="sessionsPerWeek"/>, for a service without defaults.</param>
    internal static async Task<Guid> ServiceAsync(
        SectionWorld w, string code, string mode = "Both", int? sessionMinutes = 45, int? sessionsPerWeek = 2, bool linked = true)
    {
        JsonObject attributes = new() { ["mode"] = mode };
        if (sessionMinutes is not null)
        {
            (attributes["sessionMinutes"], attributes["sessionsPerWeek"]) = (sessionMinutes, sessionsPerWeek);
        }

        Guid service = await EntryAsync(w, "services", code, attributes: attributes);
        if (linked)
        {
            await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/medical-diagnoses/{w.World.Catalog.Autism}/links/{service}", null, HttpStatusCode.OK);
        }

        return service;
    }

    /// <summary>An accommodation, linked to autism.</summary>
    internal static async Task<Guid> AccommodationAsync(SectionWorld w, string code, string type = "Tests", bool linked = true)
    {
        Guid accommodation = await EntryAsync(w, "accommodations", code, attributes: new { type });
        if (linked)
        {
            await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/medical-diagnoses/{w.World.Catalog.Autism}/links/{accommodation}", null, HttpStatusCode.OK);
        }

        return accommodation;
    }

    // ---- the requests

    protected static Task<HttpResponseMessage> TryPostAsync(HttpClient client, JsonElement iep, string part, object? body, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{IepUrl(Id(iep))}/{part}", body, version);

    protected static Task<HttpResponseMessage> TryDeleteAsync(HttpClient client, JsonElement iep, string part, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Delete, $"{IepUrl(Id(iep))}/{part}", null, version);

    protected static object Session(
        Guid serviceId, Guid? providerId, string? mode = "Individual", int? sessionsPerWeek = null, int? sessionMinutes = null, string? startDate = null,
        string? endDate = null) => new { serviceId, providerId, sessionsPerWeek, sessionMinutes, mode, startDate, endDate };

    protected static object Support(
        Guid serviceId, Guid? responsibleId, string? goal = "يشارك في اللعب", string? activities = "لقاء أسبوعي", string? startDate = null, string? endDate = null,
        string? outsideCentre = null) => new { serviceId, goal, activities, startDate, endDate, responsibleId, outsideCentre };

    /// <summary>The IEP once the service is on it.</summary>
    protected static Task<JsonElement> AddSessionAsync(HttpClient client, JsonElement iep, object body) =>
        ReadAsync(TryPostAsync(client, iep, "session-services", body));

    protected static string UrlOf(JsonElement service, string action = "") => $"session-services/{Id(service)}{action}";

    // ---- reading the answer

    /// <summary>One of the lists of services.</summary>
    protected static JsonElement[] ListOf(JsonElement iep, string list) => [.. iep.GetProperty("services").GetProperty(list).EnumerateArray()];

    protected static JsonElement[] SessionServices(JsonElement iep) => ListOf(iep, "sessionServices");

    protected static JsonElement[] SupportServices(JsonElement iep) => ListOf(iep, "supportServices");

    protected static JsonElement[] Suggested(JsonElement iep) => ListOf(iep, "suggestedSupportServices");

    protected static JsonElement Medical(JsonElement iep) => iep.GetProperty("services").GetProperty("medicalSupport");

    /// <summary><c>items</c> or <c>suggested</c>.</summary>
    protected static JsonElement[] Accommodations(JsonElement iep, string list = "items") =>
        [.. iep.GetProperty("accommodations").GetProperty(list).EnumerateArray()];

    /// <summary>The codes in one of the lists of an offer, on a line.</summary>
    protected static string OfferedCodes(JsonElement offer, string list) => string.Join(' ', CodesOf(offer, list));

    protected static string? NameOf(JsonElement person) => Text(person, "fullName");

    protected static int? Number(JsonElement of, string property) =>
        of.GetProperty(property) is { ValueKind: JsonValueKind.Number } number ? number.GetInt32() : null;

    /// <summary>Everyone who may not change the services of the IEP. The care team member and the other readers get 403, and the
    /// rest does not know that it exists.</summary>
    internal async Task AssertOnlySupervisorsAsync(SectionWorld w, JsonElement iep, params (HttpMethod Method, string Part, object? Body)[] requests)
    {
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        using HttpClient outsider = await StaffAsync(w.Ahmed, "outsider", Teacher, Riyadh);
        foreach ((HttpMethod method, string part, object? body) in requests)
        {
            string url = $"{IepUrl(Id(iep))}/{part}";
            foreach (HttpClient reader in new[] { w.Mohamed, sara, coordinator, w.Ahmed })
            {
                await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, SendVersionedAsync(reader, method, url, body, null));
            }

            foreach (HttpClient stranger in new[] { w.Omar, outsider })
            {
                await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, SendVersionedAsync(stranger, method, url, body, null));
            }
        }
    }

    /// <summary>How many events of this kind the module raised for other modules.</summary>
    protected Task<long> RaisedAsync(string name) =>
        Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where type like @type", ("type", $"Iep.Contracts.Ieps.{name},%"));
}
