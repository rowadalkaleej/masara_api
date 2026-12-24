using System.Net;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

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

    protected static async Task<JsonElement[]> MyConversationsAsync(HttpClient client) =>
        Items(await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Conversations}/mine", null, HttpStatusCode.OK));

    protected static async Task<JsonElement[]> BranchInboxAsync(HttpClient client, Guid branchId) =>
        Items(await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Conversations}/branches/{branchId}/inbox", null, HttpStatusCode.OK));

    /// <summary>The conversation notifications in the person's own in-app list, newest first.</summary>
    protected static async Task<JsonElement[]> ToldAsync(HttpClient client)
    {
        JsonElement mine = await SchoolWorld.SendAsync(client, HttpMethod.Get, "/api/v1/notifications/me?pageSize=100", null, HttpStatusCode.OK);
        return [.. Items(mine.GetProperty("page")).Where(n => Text(n, "templateKey") == MessagePosted)];
    }

    protected static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    protected static string? Text(JsonElement element, string property) => element.GetProperty(property).GetString();

    protected static JsonElement[] Items(JsonElement page) => [.. page.GetProperty("items").EnumerateArray()];

    protected static JsonElement[] Messages(JsonElement conversation) => [.. conversation.GetProperty("messages").EnumerateArray()];
}
