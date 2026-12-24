using System.Net;
using System.Reflection;
using Identity.Contracts.Users;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Integration.Tests.Conversations;

/// <summary>The files of a message that was not committed are not left in the storage, wherever the request failed. A
/// second host on the same database keeps its files in a directory of its own, so they can be counted.</summary>
public sealed class AbandonedFilesTests : ConversationTestBase, IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "masara-abandoned-" + Guid.NewGuid().ToString("N"));
    private readonly WebApplicationFactory<Program> host;
    private bool namesFail;

    public AbandonedFilesTests(ApiFactory factory)
        : base(factory) =>
        host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Files:Local:Root", root);
            builder.ConfigureTestServices(services =>
            {
                ServiceDescriptor real = services.Last(d => d.ServiceType == typeof(IUserDirectory));
                services.AddScoped(sp => FailingDirectory.Over(
                    (IUserDirectory)(real.ImplementationFactory?.Invoke(sp) ?? ActivatorUtilities.CreateInstance(sp, real.ImplementationType!)),
                    () => namesFail));
            });
        });

    [Fact]
    public async Task AFailureBeforeTheMessageIsSaved_LeavesNoFile()
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        using HttpClient khaled = OnTheHost(await w.KhaledAsync());
        await WriteWithFilesAsync(khaled, question, null, [TestFile.Pdf()]);
        Assert.Single(Files());

        // The status of the conversation cannot be read.
        await Factory.ExecuteAsync("delete from conversations.inbox_entries where \"ConversationId\" = @id", ("id", question));
        await WriteWithFilesAsync(khaled, question, null, [TestFile.Pdf(), TestFile.Image()], HttpStatusCode.InternalServerError);

        await AssertFilesAsync(1);
    }

    [Fact]
    public async Task AFailureAfterTheMessageIsSaved_LeavesNoFile()
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        using HttpClient khaled = OnTheHost(await w.KhaledAsync());
        await WriteWithFilesAsync(khaled, question, null, [TestFile.Pdf()]);

        // The names are read last, when the message is saved and only the commit is missing.
        namesFail = true;
        await WriteWithFilesAsync(khaled, question, null, [TestFile.Pdf(), TestFile.Image()], HttpStatusCode.InternalServerError);

        await AssertFilesAsync(1);
        Assert.Equal(2, await Factory.ScalarAsync<long>("select count(*) from conversations.messages"));
    }

    [Fact]
    public async Task ASenderWhoGivesUpWhileWaitingForTheirTurn_LeavesNoFile()
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        using HttpClient khaled = OnTheHost(await w.KhaledAsync());

        // Somebody else is writing in the conversation and does not finish.
        await using NpgsqlConnection other = new(Factory.ConnectionString);
        await other.OpenAsync();
        await using NpgsqlTransaction writing = await other.BeginTransactionAsync();
        await using (NpgsqlCommand hold = new("select 1 from conversations.conversations where \"Id\" = @id for update", other, writing))
        {
            hold.Parameters.AddWithValue("id", question);
            await hold.ExecuteNonQueryAsync();
        }

        using CancellationTokenSource givesUp = new();
        using MultipartFormDataContent form = new() { { new ByteArrayContent(TestFile.Pdf().Content), "files", "a.pdf" } };
        Task<HttpResponseMessage> sending = khaled.PostAsync(TestApi.Url($"{Conversations}/{question}/messages"), form, givesUp.Token);
        await AssertFilesAsync(1);
        await givesUp.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending);

        await AssertFilesAsync(0);
    }

    public void Dispose()
    {
        host.Dispose();
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private HttpClient OnTheHost(HttpClient person)
    {
        HttpClient client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = person.DefaultRequestHeaders.Authorization;
        return client;
    }

    private string[] Files() => Directory.Exists(root) ? Directory.GetFiles(root, "*", SearchOption.AllDirectories) : [];

    /// <summary>A request ends a little after its response is received.</summary>
    private async Task AssertFilesAsync(int expected)
    {
        for (int i = 0; i < 100 && Files().Length != expected; i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal(expected, Files().Length);
    }

    /// <summary>The real directory, until told to fail when names are asked for.</summary>
    public class FailingDirectory : DispatchProxy
    {
        private IUserDirectory real = null!;
        private Func<bool> fails = null!;

        internal static IUserDirectory Over(IUserDirectory real, Func<bool> fails)
        {
            IUserDirectory proxy = Create<IUserDirectory, FailingDirectory>();
            ((FailingDirectory)(object)proxy).real = real;
            ((FailingDirectory)(object)proxy).fails = fails;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.Name == nameof(IUserDirectory.GetManyAsync) && fails()
                ? throw new InvalidOperationException("The names cannot be read.")
                : targetMethod.Invoke(real, args);
    }
}
