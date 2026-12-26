using System.Globalization;
using System.Net;
using System.Text.Json;
using BuildingBlocks.Files;
using BuildingBlocks.Jobs;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Conversations;

/// <summary>What the conversation tests do over HTTP, as the person signed in on the client.</summary>
public abstract class ConversationTestBase(ApiFactory factory) : AcceptanceBase(factory)
{
    protected const string Conversations = "/api/v1/conversations";
    protected const string MessagePosted = "conversations.message_posted";

    internal Task<ConversationWorld> WorldAsync() => ConversationWorld.CreateAsync(Factory, Riyadh, Jeddah);

    protected static Task<JsonElement> OpenQuestionAsync(HttpClient client, Guid studentId, string title = "الواجبات", string message = "كيف نساعده في المنزل؟",
        HttpStatusCode expected = HttpStatusCode.Created) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Conversations}/questions", new { studentId, title, message }, expected);

    protected static Task<JsonElement> ReadConversationAsync(HttpClient client, Guid id, HttpStatusCode expected = HttpStatusCode.OK) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Conversations}/{id}", null, expected);

    protected static Task<JsonElement> WriteAsync(HttpClient client, Guid id, string text, HttpStatusCode expected = HttpStatusCode.Created) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Conversations}/{id}/messages", new { text }, expected);

    /// <summary>Writes a message with files, as a form.</summary>
    internal static Task<JsonElement> WriteWithFilesAsync(HttpClient client, Guid id, string? text, TestFile[] files, HttpStatusCode expected = HttpStatusCode.Created) =>
        PostFormAsync(client, $"{Conversations}/{id}/messages", [("text", text)], files, expected);

    internal static async Task<JsonElement> PostFormAsync(HttpClient client, string url, (string Name, string? Value)[] fields, TestFile[] files, HttpStatusCode expected)
    {
        using MultipartFormDataContent form = [];
        foreach ((string name, string? value) in fields.Where(f => f.Value is not null))
        {
            form.Add(new StringContent(value!), name);
        }

        foreach (TestFile file in files)
        {
            form.Add(new ByteArrayContent(file.Content), "files", file.Name);
        }

        HttpResponseMessage response = await client.PostAsync(TestApi.Url(url), form);
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{url}: {(int)response.StatusCode} {body}");
        return body.Length == 0 ? default : JsonElement.Parse(body);
    }

    protected static Task<HttpResponseMessage> OpenFileAsync(HttpClient client, Guid id, Guid attachmentId) =>
        client.GetAsync(TestApi.Url($"{Conversations}/{id}/attachments/{attachmentId}"));

    protected static Task<JsonElement> EditAsync(HttpClient client, Guid id, Guid messageId, string? text, HttpStatusCode expected = HttpStatusCode.OK) =>
        SchoolWorld.SendAsync(client, HttpMethod.Put, $"{Conversations}/{id}/messages/{messageId}", new { text }, expected);

    protected static Task<JsonElement> DeleteAsync(HttpClient client, Guid id, Guid messageId, HttpStatusCode expected = HttpStatusCode.NoContent) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Conversations}/{id}/messages/{messageId}/delete", null, expected);

    protected static Task<JsonElement> HideAsync(HttpClient client, Guid id, Guid messageId, HttpStatusCode expected = HttpStatusCode.NoContent) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Conversations}/{id}/messages/{messageId}/hide", null, expected);

    protected static Task<JsonElement> AuditAsync(HttpClient client, Guid id, HttpStatusCode expected = HttpStatusCode.OK) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Conversations}/{id}/audit", null, expected);

    /// <summary>The message as the person reads it in the conversation.</summary>
    protected static async Task<JsonElement> ReadMessageAsync(HttpClient client, Guid id, Guid messageId) =>
        Messages(await ReadConversationAsync(client, id)).Single(m => Id(m) == messageId);

    /// <summary>Asserts that the text, the file and its bytes are all still stored, although nobody can read them.</summary>
    internal async Task AssertStillStoredAsync(Guid messageId, string text, TestFile file)
    {
        Assert.Equal(text, await Factory.ScalarAsync<string>("select \"Text\" from conversations.messages where \"Id\" = @id", ("id", messageId)));
        string key = await Factory.ScalarAsync<string>("select \"StorageKey\" from conversations.attachments where \"MessageId\" = @id", ("id", messageId));
        StoredFile? stored = await Factory.Services.GetRequiredService<IFileStorage>().OpenReadAsync(key);
        Assert.NotNull(stored);
        using MemoryStream bytes = new();
        await using (stored.Content)
        {
            await stored.Content.CopyToAsync(bytes);
        }

        Assert.Equal(file.Content, bytes.ToArray());
    }

    protected static JsonElement[] Attachments(JsonElement message) => [.. message.GetProperty("attachments").EnumerateArray()];

    protected static async Task<JsonElement[]> MyConversationsAsync(HttpClient client) =>
        Items(await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Conversations}/mine", null, HttpStatusCode.OK));

    protected static async Task<JsonElement[]> BranchInboxAsync(HttpClient client, Guid branchId) =>
        Items(await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Conversations}/branches/{branchId}/inbox", null, HttpStatusCode.OK));

    protected static Task<JsonElement> InboxRefusedAsync(HttpClient client, Guid branchId) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Conversations}/branches/{branchId}/inbox", null, HttpStatusCode.NotFound);

    protected static Task<JsonElement> CloseAsync(HttpClient client, Guid id, HttpStatusCode expected = HttpStatusCode.NoContent) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Conversations}/{id}/close", null, expected);

    protected static Task<JsonElement> AddMemberAsync(HttpClient client, Guid id, Guid userId, string? permission = "ReadAndWrite",
        HttpStatusCode expected = HttpStatusCode.Created) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Conversations}/{id}/members", new { userId, permission }, expected);

    protected static Task<JsonElement> SetPermissionAsync(HttpClient client, Guid id, Guid userId, string? permission, HttpStatusCode expected = HttpStatusCode.OK) =>
        SchoolWorld.SendAsync(client, HttpMethod.Put, $"{Conversations}/{id}/members/{userId}", new { permission }, expected);

    protected static Task<JsonElement> RemoveMemberAsync(HttpClient client, Guid id, Guid userId, HttpStatusCode expected = HttpStatusCode.NoContent) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Conversations}/{id}/members/{userId}/remove", null, expected);

    /// <summary>The care team members the person can add to the conversation.</summary>
    protected static Task<JsonElement> CandidatesAsync(HttpClient client, Guid id, HttpStatusCode expected = HttpStatusCode.OK) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Conversations}/{id}/members/candidates", null, expected);

    /// <summary>The conversations the person was added to.</summary>
    protected static async Task<JsonElement[]> AddedToAsync(HttpClient client) =>
        Items(await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Conversations}/added", null, HttpStatusCode.OK));

    /// <summary>Hides the whole conversation.</summary>
    protected static Task<JsonElement> HideConversationAsync(HttpClient client, Guid id, string? reason = "فُتحت بالخطأ",
        HttpStatusCode expected = HttpStatusCode.NoContent) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Conversations}/{id}/hide", new { reason }, expected);

    /// <summary>Moves the conversation to another student.</summary>
    protected static Task<JsonElement> MoveAsync(HttpClient client, Guid id, Guid studentId, string? reason = "فُتحت عن طالب آخر",
        HttpStatusCode expected = HttpStatusCode.NoContent) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Conversations}/{id}/move", new { studentId, reason }, expected);

    /// <summary>The students the person can move the conversation to.</summary>
    protected static Task<JsonElement> MoveCandidatesAsync(HttpClient client, Guid id, HttpStatusCode expected = HttpStatusCode.OK) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Conversations}/{id}/move/candidates", null, expected);

    /// <summary>Sets the student's status, on their file: Withdrawn, Transferred or Graduated is having left the school.</summary>
    internal static async Task SetStatusAsync(ConversationWorld w, Guid student, string status) =>
        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Put, $"/api/v1/students/{student}/status", new { status }, HttpStatusCode.OK);

    /// <summary>What the host does for the branch inboxes every few minutes: background loops are off in tests.</summary>
    protected Task RunInboxJobAsync() => RunInboxJobAsync(Factory.Services);

    protected static async Task RunInboxJobAsync(IServiceProvider host)
    {
        await using AsyncServiceScope scope = host.CreateAsyncScope();
        await scope.ServiceProvider.GetServices<IPeriodicJob>().Single(j => j.Name == "conversations.branch-inbox").RunAsync(CancellationToken.None);
    }

    protected static Task<JsonElement> ReadResponseTimeAsync(HttpClient client, HttpStatusCode expected = HttpStatusCode.OK) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Conversations}/response-time", null, expected);

    /// <summary>Sets the response time of the school; null leaves it empty.</summary>
    protected static Task<JsonElement> SetResponseTimeAsync(HttpClient client, object? workingDays, HttpStatusCode expected = HttpStatusCode.OK) =>
        SchoolWorld.SendAsync(client, HttpMethod.Put, $"{Conversations}/response-time", new { workingDays }, expected);

    /// <summary>The conversation notifications in the person's own in-app list, newest first.</summary>
    protected static async Task<JsonElement[]> ToldAsync(HttpClient client, string templateKey = MessagePosted)
    {
        JsonElement mine = await SchoolWorld.SendAsync(client, HttpMethod.Get, "/api/v1/notifications/me?pageSize=100", null, HttpStatusCode.OK);
        return [.. Items(mine.GetProperty("page")).Where(n => Text(n, "templateKey") == templateKey)];
    }

    /// <summary>For each of the person's notifications about this conversation, newest first: whether it is handled.</summary>
    protected static Task<IEnumerable<bool>> HandledAsync(HttpClient client, Guid id, string templateKey = MessagePosted) =>
        AreSetAsync(client, id, templateKey, "handledAt");

    /// <summary>The same: whether they have read it.</summary>
    protected static Task<IEnumerable<bool>> ReadAsync(HttpClient client, Guid id, string templateKey = MessagePosted) =>
        AreSetAsync(client, id, templateKey, "readAt");

    private static async Task<IEnumerable<bool>> AreSetAsync(HttpClient client, Guid id, string templateKey, string time) =>
        (await ToldAsync(client, templateKey)).Where(n => Text(n, "link") == $"/conversations/{id}").Select(n => IsSet(n, time));

    /// <summary>The person's unread count. The unread list holds as many.</summary>
    protected static async Task<int> UnreadAsync(HttpClient client)
    {
        JsonElement unread = await SchoolWorld.SendAsync(client, HttpMethod.Get, "/api/v1/notifications/me?unread=true&pageSize=100", null, HttpStatusCode.OK);
        int count = unread.GetProperty("unreadCount").GetInt32();
        Assert.Equal(count, Items(unread.GetProperty("page")).Length);
        return count;
    }

    protected static bool IsSet(JsonElement element, string property) => element.GetProperty(property).ValueKind != JsonValueKind.Null;

    /// <summary>The date in Riyadh that many days from now.</summary>
    protected string InDays(int days) =>
        Factory.Clock.GetUtcNow().ToOffset(TimeSpan.FromHours(3)).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    protected static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    protected static string? Text(JsonElement element, string property) => element.GetProperty(property).GetString();

    protected static bool Flag(JsonElement element, string property) => element.GetProperty(property).GetBoolean();

    protected static JsonElement[] Items(JsonElement page) => [.. page.GetProperty("items").EnumerateArray()];

    protected static JsonElement[] Messages(JsonElement conversation) => [.. conversation.GetProperty("messages").EnumerateArray()];
}
