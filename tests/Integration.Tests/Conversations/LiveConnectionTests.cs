using System.Net;
using System.Text.Json;
using Integration.Tests.Students;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Integration.Tests.Conversations;

/// <summary>The connection itself: who opens one, how long it lasts, and what it costs.</summary>
public sealed class LiveConnectionTests(ApiFactory factory) : LiveTestBase(factory)
{
    [Fact]
    public async Task WithoutAValidSignIn_ThereIsNoLiveConnection()
    {
        using ConversationWorld w = await WorldAsync();
        using HttpClient nobody = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await nobody.GetAsync(TestApi.Url(LiveClient.Url))).StatusCode);

        // A token in the address is not a sign-in: addresses end up in logs.
        string token = (await w.KhaledAsync()).DefaultRequestHeaders.Authorization!.Parameter!;
        Assert.Equal(HttpStatusCode.Unauthorized, (await nobody.GetAsync(TestApi.Url($"{LiveClient.Url}?access_token={token}"))).StatusCode);

        HttpClient khaled = await w.KhaledAsync();
        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Post, $"/api/v1/identity/users/{w.KhaledId}/revoke-access", null, HttpStatusCode.NoContent);
        Assert.Equal(HttpStatusCode.Unauthorized, (await khaled.GetAsync(TestApi.Url(LiveClient.Url))).StatusCode);
    }

    [Fact]
    public async Task ARevokedSession_EndsItsConnection_AndNobodyElses()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());
        LiveClient hind = await ConnectAsync(await w.HindAsync());

        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Post, $"/api/v1/identity/users/{w.KhaledId}/revoke-access", null, HttpStatusCode.NoContent);
        await SweepAsync();

        Assert.Empty(await khaled.EndAsync());
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await hind.NextAsync("messagePosted");
    }

    [Fact]
    public async Task ARevokedSession_ReceivesNothingMore_AlsoBeforeTheHostLooks()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());

        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Post, $"/api/v1/identity/users/{w.KhaledId}/revoke-access", null, HttpStatusCode.NoContent);
        await WriteAsync(await w.HudaAsync(), id, "رد");

        Assert.Empty(await khaled.EndAsync());
    }

    [Fact]
    public async Task AConnection_EndsWithItsToken_AndTheClientConnectsAgainWithAFreshOne()
    {
        using ConversationWorld w = await WorldAsync();
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());
        await SweepAsync();

        // Longer than a token lasts.
        w.MoveOn(TimeSpan.FromMinutes(20));
        await SweepAsync();
        Assert.Empty(await khaled.EndAsync());

        Guid id = Id(await OpenQuestionAsync(await w.HindAsync(), w.Student));
        LiveClient again = await ConnectAsync(await w.KhaledAsync());
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await again.NextAsync("messagePosted");
    }

    [Fact]
    public async Task AQuietConnection_IsKeptAlive()
    {
        using ConversationWorld w = await WorldAsync();
        using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.UseSetting("Conversations:Live:KeepAliveSeconds", "1"));
        await using LiveClient khaled = await LiveClient.ConnectAsync(On(host, await w.KhaledAsync()));

        Assert.Equal(LiveClient.KeepAlive, (await khaled.NextAsync(includeKeepAlive: true)).Name);
        Assert.Equal(LiveClient.KeepAlive, (await khaled.NextAsync(includeKeepAlive: true)).Name);
    }

    [Fact]
    public async Task TheFirstEvent_SaysHowOftenToExpectOne_AndNoProxyMayHoldEventsBack()
    {
        using ConversationWorld w = await WorldAsync();
        using HttpRequestMessage request = new(HttpMethod.Get, TestApi.Url(LiveClient.Url));
        using HttpResponseMessage response = await (await w.KhaledAsync()).SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

        Assert.Contains("no-store", response.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
        Assert.Equal("no", response.Headers.GetValues("X-Accel-Buffering").Single());
        using StreamReader reader = new(await response.Content.ReadAsStreamAsync());
        Assert.Equal("event: connected", await reader.ReadLineAsync());
        string data = (await reader.ReadLineAsync())!["data: ".Length..];
        Assert.InRange(JsonElement.Parse(data).GetProperty("keepAliveSeconds").GetInt32(), 1, 20);
    }

    [Fact]
    public async Task APerson_HasTenConnectionsAtMost_AndTheOldestCloses()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient hind = await ConnectAsync(await w.HindAsync());
        List<LiveClient> khaleds = [];
        for (int i = 0; i < 11; i++)
        {
            khaleds.Add(await ConnectAsync(await w.KhaledAsync()));
        }

        Assert.Empty(await khaleds[0].EndAsync());
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await hind.NextAsync("messagePosted");
        foreach (LiveClient live in khaleds.Skip(1))
        {
            await live.NextAsync("messagePosted");
        }
    }

    [Fact]
    public async Task OpenConnections_HoldNoDatabaseConnection()
    {
        using ConversationWorld w = await WorldAsync();
        string few = new NpgsqlConnectionStringBuilder(Factory.ConnectionString) { MaxPoolSize = 3, Timeout = 5 }.ConnectionString;
        using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:DefaultConnection", few));
        HttpClient khaled = On(host, await w.KhaledAsync());
        List<LiveClient> open = [];
        for (int i = 0; i < 10; i++)
        {
            open.Add(await LiveClient.ConnectAsync(khaled));
        }

        await OpenQuestionAsync(khaled, w.Student);

        foreach (LiveClient live in open)
        {
            await live.NextAsync("conversationOpened");
            await live.DisposeAsync();
        }
    }

    [Fact]
    public async Task Connections_EndAtOnce_WhenTheHostStops()
    {
        using ConversationWorld w = await WorldAsync();
        using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(_ => { });
        await using LiveClient khaled = await LiveClient.ConnectAsync(On(host, await w.KhaledAsync()));

        host.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();

        Assert.Empty(await khaled.EndAsync());
    }

    [Fact]
    public async Task OverARealSocket_TheHostClosesARevokedConnectionByItself_AndStopsAtOnce()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.UseSetting(BuildingBlocks.BackgroundLoops.EnabledKey, "true"));
        host.UseKestrel(o => o.Listen(IPAddress.Loopback, 0));
        host.StartServer();
        LiveClient khaled = await LiveClient.ConnectAsync(On(host, await w.KhaledAsync()));
        LiveClient hind = await LiveClient.ConnectAsync(On(host, await w.HindAsync()));
        await WriteAsync(On(host, await w.HudaAsync()), id, "رد");
        await khaled.NextAsync("messagePosted");
        await hind.NextAsync("messagePosted");

        await SchoolWorld.SendAsync(On(host, await w.AhmedAsync()), HttpMethod.Post, $"/api/v1/identity/users/{w.KhaledId}/revoke-access", null,
            HttpStatusCode.NoContent);
        Assert.DoesNotContain(await khaled.EndAsync(), e => e.Name != "statusChanged");

        long stopping = System.Diagnostics.Stopwatch.GetTimestamp();
        await host.DisposeAsync();
        Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(stopping) < TimeSpan.FromSeconds(10), "The host waited for a live connection.");
        await hind.EndAsync();
    }
}