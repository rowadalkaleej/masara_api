using System.Net;
using System.Net.ServerSentEvents;
using System.Text.Json;
using System.Threading.Channels;

namespace Integration.Tests.Conversations;

/// <summary>One event as it came over the live connection.</summary>
internal sealed record LiveItem(string Name, string Raw)
{
    public JsonElement Data { get; } = JsonElement.Parse(Raw);

    public Guid Guid(string property) => Data.GetProperty(property).GetGuid();
}

/// <summary>A person's open live connection. Events are waited for, with a timeout; that somebody receives nothing is
/// shown by the next event that must arrive.</summary>
internal sealed class LiveClient : IAsyncDisposable
{
    public const string Url = "/api/v1/conversations/live";
    public const string KeepAlive = "keepAlive";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly Channel<LiveItem> received = Channel.CreateUnbounded<LiveItem>();
    private readonly Task reading;
    private volatile bool closing;

    private LiveClient(HttpResponseMessage response)
    {
        Response = response;
        reading = ReadAsync();
    }

    public HttpResponseMessage Response { get; }

    /// <summary>Whether the response broke off instead of coming to its end.</summary>
    public bool WasCut { get; private set; }

    /// <summary>Opens the connection and waits for its first event.</summary>
    public static async Task<LiveClient> ConnectAsync(HttpClient client)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, TestApi.Url(Url));
        HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).WaitAsync(Timeout);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        LiveClient live = new(response);
        Assert.Equal("connected", (await live.NextAsync(includeKeepAlive: true)).Name);
        return live;
    }

    public async Task<LiveItem> NextAsync(bool includeKeepAlive = false)
    {
        using CancellationTokenSource timeout = new(Timeout);
        while (true)
        {
            LiveItem next = await received.Reader.ReadAsync(timeout.Token);
            if (includeKeepAlive || next.Name != KeepAlive)
            {
                return next;
            }
        }
    }

    /// <summary>The next event, which must be this one.</summary>
    public async Task<LiveItem> NextAsync(string name)
    {
        LiveItem next = await NextAsync();
        Assert.True(next.Name == name, $"Expected {name}, received {next.Name}: {next.Raw}");
        return next;
    }

    /// <summary>The next event of this name, whatever comes before it.</summary>
    public async Task<LiveItem> SkipToAsync(string name)
    {
        while (true)
        {
            LiveItem next = await NextAsync();
            if (next.Name == name)
            {
                return next;
            }
        }
    }

    /// <summary>Waits until the server ends the connection; what still came before that is returned.</summary>
    public async Task<LiveItem[]> EndAsync()
    {
        await reading.WaitAsync(Timeout);
        List<LiveItem> last = [];
        while (received.Reader.TryRead(out LiveItem? item))
        {
            last.Add(item);
        }

        return [.. last.Where(i => i.Name != KeepAlive)];
    }

    public async ValueTask DisposeAsync()
    {
        closing = true;
        Response.Dispose();
        await reading.WaitAsync(Timeout);
    }

    private async Task ReadAsync()
    {
        try
        {
            Stream stream = await Response.Content.ReadAsStreamAsync();
            await foreach (SseItem<string> item in SseParser.Create(stream).EnumerateAsync())
            {
                received.Writer.TryWrite(new LiveItem(item.EventType, item.Data));
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException
            || closing && ex is InvalidOperationException)
        {
            // Closed by this side, or cut by the server. When this side closes between two reads, the next one is refused
            // as an invalid operation.
            WasCut = true;
        }
        finally
        {
            received.Writer.TryComplete();
        }
    }
}
