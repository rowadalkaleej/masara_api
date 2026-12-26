using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text.Json;
using Identity.Contracts.Users;
using Integration.Tests.Students;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Students.Contracts;

namespace Integration.Tests.Conversations;

/// <summary>What the tests of the live connection share. Every connection opened with <see cref="ConnectAsync"/> is
/// closed at the end of the test.</summary>
public abstract class LiveTestBase(ApiFactory factory) : ConversationTestBase(factory), IAsyncLifetime
{
    private readonly List<LiveClient> open = [];

    /// <summary>Opens a connection and waits until the others have been told, which the server does after the first event:
    /// whoever connects next then hears nothing of this one.</summary>
    internal async Task<LiveClient> ConnectAsync(HttpClient client)
    {
        LiveClient live = await LiveClient.ConnectAsync(client);
        open.Add(live);
        await UntilAnnouncedAsync(Factory.Services);
        return live;
    }

    /// <summary>Waits until everyone online on the host, or the one user, has been announced.</summary>
    internal static async Task UntilAnnouncedAsync(IServiceProvider host, Guid? userId = null)
    {
        Type type = Assembly.Load("Conversations.Application").GetType("Conversations.Application.Core.Live.ILiveConnections", throwOnError: true)!;
        PropertyInfo unannounced = type.GetProperty("Unannounced")!;
        object connections = host.GetRequiredService(type);
        long start = Stopwatch.GetTimestamp();
        while (((IReadOnlyList<Guid>)unannounced.GetValue(connections)!).Any(u => userId is null || u == userId))
        {
            Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(20), "Coming online was not told.");
            await Task.Delay(10);
        }
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        foreach (LiveClient live in open)
        {
            await live.DisposeAsync();
        }

        await Factory.LiveRequests.WhenNoneAsync().WaitAsync(TimeSpan.FromSeconds(20));
    }

    /// <summary>What the host does every few seconds: background loops are off in tests, and only Contracts are public.</summary>
    internal static async Task SweepAsync(IServiceProvider host)
    {
        IHostedService sweeper = host.GetServices<IHostedService>().Single(s => s.GetType().Name == "LiveSweeper");
        MethodInfo sweep = sweeper.GetType().GetMethod("SweepAsync", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
        await (Task)sweep.Invoke(sweeper, [CancellationToken.None])!;
    }

    internal Task SweepAsync() => SweepAsync(Factory.Services);

    /// <summary>Another host over the same database, on which looking up names fails when the test says so.</summary>
    internal WebApplicationFactory<Program> HostWithNames(Func<bool> fail) => Factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
    {
        ServiceDescriptor real = services.Last(d => d.ServiceType == typeof(IUserDirectory));
        services.AddScoped(sp => AbandonedFilesTests.FailingDirectory.Over(
            (IUserDirectory)ActivatorUtilities.CreateInstance(sp, real.ImplementationType!), fail));
    }));

    /// <summary>Another host over the same database, on which asking for a user's children goes as the test says.</summary>
    internal WebApplicationFactory<Program> HostWithStudents(StudentsTrouble trouble) => Factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
    {
        ServiceDescriptor real = services.Last(d => d.ServiceType == typeof(IStudentDirectory));
        services.AddScoped<IStudentDirectory>(sp => new UnreliableStudents(
            (IStudentDirectory)ActivatorUtilities.CreateInstance(sp, real.ImplementationType!), trouble));
    }));

    /// <summary>The server notices a closed connection a little later, and writes the time down.</summary>
    internal async Task<DateTimeOffset> SeenLastAsync(Guid userId)
    {
        for (int i = 0; i < 200; i++)
        {
            if (await Factory.ScalarAsync<long>("select count(*) from conversations.last_seen where \"UserId\" = @id", ("id", userId)) == 1)
            {
                return await Factory.ScalarAsync<DateTime>("select \"At\" from conversations.last_seen where \"UserId\" = @id", ("id", userId));
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("The end of the connection was not written down.");
    }

    internal static bool IsOnline(JsonElement presence) => presence.GetProperty("isOnline").GetBoolean();

    internal static DateTimeOffset? LastSeenAt(JsonElement presence) =>
        presence.GetProperty("lastSeenAt") is { ValueKind: not JsonValueKind.Null } at ? at.GetDateTimeOffset() : null;

    internal static int ForSeconds(LiveItem typing) => typing.Data.GetProperty("forSeconds").GetInt32();

    /// <summary>Takes Khaled's access to Salem away. Hind becomes the primary guardian, and Khaled keeps his sign-in
    /// through another child.</summary>
    internal static async Task TakeKhaledsAccessAsync(ConversationWorld w)
    {
        HttpClient ahmed = await w.AhmedAsync();
        await SetLinkAsync(ahmed, w.Student, w.HindId, new { relation = "Aunt", hasAccess = true, isPrimary = true });
        await FamilyTests.AddGuardianAsync(ahmed, w.OtherStudent, new { userId = w.KhaledId, link = new { relation = "Uncle", hasAccess = true } });
        await SetLinkAsync(ahmed, w.Student, w.KhaledId, new { relation = "Father", hasAccess = false });
    }

    internal static Task TypeAsync(HttpClient client, Guid id, HttpStatusCode expected = HttpStatusCode.NoContent) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Conversations}/{id}/typing", null, expected);

    internal static Task ReadUpToAsync(HttpClient client, Guid id, Guid? messageId, HttpStatusCode expected = HttpStatusCode.NoContent) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Conversations}/{id}/read", new { messageId }, expected);

    /// <summary>The person, signed in on another host over the same database.</summary>
    internal static HttpClient On(WebApplicationFactory<Program> host, HttpClient person)
    {
        HttpClient client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = person.DefaultRequestHeaders.Authorization;
        return client;
    }

    internal static string[] Properties(JsonElement element) => [.. element.EnumerateObject().Select(p => p.Name)];

    protected static Task SetLinkAsync(HttpClient client, Guid student, Guid user, object link) =>
        SchoolWorld.SendAsync(client, HttpMethod.Put, $"/api/v1/students/{student}/parents/{user}", new { link }, HttpStatusCode.OK);
}
