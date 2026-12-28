using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Jobs;
using Integration.Tests.Students;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Erasure;

/// <summary>What the tests of the ways to an erasure share: a request, a hold and the end of a period, over HTTP.</summary>
public abstract class ErasureRequestTestBase(ApiFactory factory) : ErasureTestBase(factory)
{
    protected const string Requests = Students + "/erasure-requests";
    protected const string Holds = Students + "/erasure-holds";
    protected const string Ended = Students + "/ended-periods";
    protected const string Contact = "0591234577";

    private protected static readonly string[] Rest = ["Rest"];
    private protected static readonly string[] Medical = ["Medical"];
    private protected static readonly string[] Both = ["Rest", "Medical"];

    /// <summary>The date it is in Riyadh.</summary>
    protected DateOnly Today => DateOnly.FromDateTime(Factory.Clock.GetUtcNow().UtcDateTime.AddHours(3));

    protected static Task<HttpResponseMessage> PostAsync(HttpClient client, string url, object? body = null) =>
        client.PostAsJsonAsync(TestApi.Url(url), body ?? new { });

    protected static Task<JsonElement> GetAsync(HttpClient client, string url) => SchoolWorld.SendAsync(client, HttpMethod.Get, url, null, HttpStatusCode.OK);

    protected static object FormerGuardian(string? contact = Contact, string? proof = null) =>
        new { askedBy = "FormerGuardian", name = "منيرة السابقة", relation = "Aunt", contact, guardianshipProof = proof };

    protected static async Task<Guid> RecordAsync(HttpClient client, Guid student, object? input = null) =>
        (await SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Students}/{student}/erasure-requests", input ?? FormerGuardian(), HttpStatusCode.Created)).GetProperty("id").GetGuid();

    protected static Task<HttpResponseMessage> ApproveAsync(HttpClient client, Guid request, bool? tell = false, string? note = null, string[]? parts = null) =>
        PostAsync(client, $"{Requests}/{request}/approve", new { parts = parts ?? Rest, tell, note });

    protected static Task<HttpResponseMessage> RefuseAsync(HttpClient client, Guid request, bool? tell = false, string? reason = "CourtCase", string? note = null) =>
        PostAsync(client, $"{Requests}/{request}/refuse", new { reason, tell, note });

    protected static Task<HttpResponseMessage> PlaceHoldAsync(HttpClient client, Guid student, string? reason = "CourtCase", string? note = null) =>
        PostAsync(client, $"{Students}/{student}/erasure-hold", new { reason, note });

    protected static Task<HttpResponseMessage> LiftHoldAsync(HttpClient client, Guid student) => PostAsync(client, $"{Students}/{student}/erasure-hold/lift");

    protected static Task<HttpResponseMessage> EraseEndedAsync(HttpClient client, Guid student, string[] parts) =>
        PostAsync(client, $"{Students}/{student}/erase", new { parts });

    private protected static async Task<JsonElement> OkAsync(Task<HttpResponseMessage> request, HttpStatusCode expected = HttpStatusCode.OK)
    {
        HttpResponseMessage response = await request;
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode} {text}");
        return text.Length == 0 ? default : JsonElement.Parse(text);
    }

    /// <summary>The student left so long ago, by an interval of PostgreSQL.</summary>
    protected Task LeftAgoAsync(Guid student, string interval) =>
        Factory.ExecuteAsync("update students.students set \"LeftAt\" = now() - cast(@ago as interval) where \"Id\" = @id", ("ago", interval), ("id", student));

    /// <summary>Nothing of the student was erased.</summary>
    protected async Task AssertUntouchedAsync(Guid student)
    {
        Assert.Equal(0, await CountAsync("students.erasures where \"StudentId\" = @id", ("id", student)));
        Assert.Equal(1, await CountAsync("students.student_guardians where \"StudentId\" = @id", ("id", student)));
    }

    protected static string[] Strings(JsonElement array) => [.. array.EnumerateArray().Select(e => e.GetString()!)];

    protected static Guid[] StudentsIn(JsonElement ended, string list) => [.. ended.GetProperty(list).EnumerateArray().Select(e => e.GetProperty("studentId").GetGuid())];

    /// <summary>The message goes out, and then the answer that it did comes back.</summary>
    protected async Task DeliverAsync()
    {
        await Factory.ProcessOutboxAsync();
        await Factory.ProcessOutboxAsync();
    }

    protected async Task RunJobAsync(string name)
    {
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetServices<IPeriodicJob>().Single(j => j.Name == name).RunAsync(CancellationToken.None);
    }
}
