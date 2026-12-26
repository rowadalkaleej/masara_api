using System.Net;
using System.Text.Json;

namespace Integration.Tests.Diagnosis;

/// <summary>What the tests of the guardian's own view share: the routes of the guardian, hiding, and the parent items.</summary>
public abstract class GuardianViewTestBase(ApiFactory factory) : ApprovalTestBase(factory)
{
    protected const string StudentNotFound = "diagnosis.students.not_found";
    protected const string FileNotFound = "diagnosis.medical_files.not_found";

    protected static string MyChild(Guid student) => $"{Diagnosis}/my-children/{student}";

    protected static string MyDiagnosis(Guid student, Guid diagnosis) => $"{MyChild(student)}/educational-diagnoses/{diagnosis}";

    protected static string MyFile(Guid student, Guid file) => $"{MyChild(student)}/medical-files/{file}";

    protected static Task<JsonElement> ViewAsync(HttpClient guardian, Guid student) => GetAsync(guardian, $"{MyChild(student)}/diagnosis");

    protected static JsonElement[] ListOf(JsonElement element, string property) => [.. element.GetProperty(property).EnumerateArray()];

    /// <summary>The names of the fields, in alphabetical order.</summary>
    protected static string Fields(JsonElement element) =>
        string.Join(' ', element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    /// <summary>None of these texts is anywhere in the answer.</summary>
    protected static void AssertWithout(JsonElement answer, params string[] texts) =>
        Assert.All(texts, text => Assert.DoesNotContain(text, answer.GetRawText(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Attaches a file and answers with its id.</summary>
    protected static async Task<Guid> AttachFileAsync(HttpClient client, Guid record, string fileName, string kind = "Report")
    {
        using MultipartFormDataContent form = new() { { new StringContent(kind), "kind" }, { new ByteArrayContent(Pdf), "file", fileName } };
        JsonElement item = await ReadAsync(client.PostAsync(TestApi.Url($"{Diagnosis}/medical-diagnoses/{record}/files"), form), HttpStatusCode.Created);
        return Id(Files(item).Single(f => Text(f, "fileName") == fileName));
    }

    /// <summary>Makes a teacher in Jeddah the second guardian of the student. She works for the school and not for him.</summary>
    protected async Task<HttpClient> MotherAsync(HttpClient ahmed, Guid student, bool hasAccess = true)
    {
        Guid mother = await CreateUserAsync(ahmed, "mother", Teacher, Jeddah);
        await SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/parents",
            new { userId = mother, link = new { relation = "Mother", hasAccess } }, HttpStatusCode.Created);
        return await SignInNewUserAsync("mother", Jeddah);
    }

    protected static Task<HttpResponseMessage> TryHideAsync(HttpClient client, string part, Guid id, object? isHidden) =>
        SendVersionedAsync(client, HttpMethod.Put, $"{Diagnosis}/{part}/{id}/guardian-visibility", new { isHidden }, null);

    protected static async Task HideAsync(HttpClient client, string part, Guid id, bool isHidden = true)
    {
        HttpResponseMessage response = await TryHideAsync(client, part, id, isHidden);
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    protected Task<Guid> GuardianIdAsync() => Factory.ScalarAsync<Guid>("select \"Id\" from identity.users where \"NormalizedPhone\" = '+966580000001'");

    /// <summary>What went out of the app.</summary>
    protected string[] Sent() => [.. Factory.Console.Lines.Where(l => l.Contains("[notifications:console]", StringComparison.Ordinal))];

    // The parts that can be hidden, as the routes name them.
    protected const string OfRecord = "medical-diagnoses";
    protected const string OfFile = "medical-files";
    protected const string OfDiagnosis = "educational-diagnoses";
    protected const string OfSection = "sections";
}
