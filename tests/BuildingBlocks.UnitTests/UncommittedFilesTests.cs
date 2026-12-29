using BuildingBlocks.Behaviors;
using BuildingBlocks.Files;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace BuildingBlocks.UnitTests;

/// <summary>What becomes of the files of a request that ends with its command committed, or without that.</summary>
public sealed class UncommittedFilesTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "masara-files-" + Guid.NewGuid().ToString("N"));
    private readonly AfterCommit afterCommit = new(NullLogger<AfterCommit>.Instance);
    private readonly CountingLog log = new();
    private readonly UncommittedFiles files;

    public UncommittedFilesTests() =>
        files = new UncommittedFiles(new LocalDiskFileStorage(root, TimeProvider.System), afterCommit, log);

    [Fact]
    public async Task AFile_StaysOnceItsCommandIsCommitted()
    {
        await SaveAsync();
        await afterCommit.CommitAsync(new Commit());
        await files.DisposeAsync();

        Assert.Single(Stored());
        Assert.Equal(0, log.Lines);
    }

    [Fact]
    public async Task ACommit_IsNotCancelledWithTheRequest()
    {
        Commit commit = new();
        await afterCommit.CommitAsync(commit);
        Assert.False(commit.Token!.Value.CanBeCanceled);
    }

    /// <summary>The database answers that it rolled back.</summary>
    [Fact]
    public async Task AFile_GoesWithTheRequest_WhenTheDatabaseRefusesTheCommit()
    {
        await SaveAsync();
        await Assert.ThrowsAsync<PostgresException>(() => afterCommit.CommitAsync(new Commit(new PostgresException("Refused.", "ERROR", "ERROR", "23514"))));
        await files.DisposeAsync();

        Assert.Empty(Stored());
    }

    /// <summary>The row can be there: the connection broke, or the server ended it after the commit.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFile_Stays_WithALineInTheLog_WhenNobodyCanTell(bool isEndedByTheServer)
    {
        await SaveAsync();
        Exception broken = isEndedByTheServer ? new PostgresException("Ended.", "FATAL", "FATAL", "57P01") : new NpgsqlException("Broken.");
        await Assert.ThrowsAnyAsync<NpgsqlException>(() => afterCommit.CommitAsync(new Commit(broken)));
        await files.DisposeAsync();

        Assert.Single(Stored());
        Assert.Equal(1, log.Lines);
    }

    /// <summary>A command that failed says nothing about the one after it in the same scope.</summary>
    [Fact]
    public async Task TheFileOfACommandThatFailed_GoesAlsoWhenTheNextOneIsCommitted()
    {
        await SaveAsync();
        afterCommit.Discard();
        await afterCommit.CommitAsync(new Commit());
        await files.DisposeAsync();

        Assert.Empty(Stored());
    }

    /// <summary>The handler was done, and then the command failed, or the commit did.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFile_GoesWithTheRequest_WhenItsCommandIsNotCommitted(bool isDiscarded)
    {
        await SaveAsync();
        Assert.Single(Stored());
        if (isDiscarded)
        {
            afterCommit.Discard();
        }

        await files.DisposeAsync();

        Assert.Empty(Stored());
    }

    [Fact]
    public async Task AFile_WhoseRowCannotBeSaved_GoesAtOnce_AndTheOthersStay()
    {
        await SaveAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            files.SaveWithAsync<int>("%PDF-1.7"u8.ToArray(), DocumentContentSniffer.Pdf, _ => throw new InvalidOperationException(), CancellationToken.None));

        Assert.Single(Stored());
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private Task<int> SaveAsync() => files.SaveWithAsync("%PDF-1.7"u8.ToArray(), DocumentContentSniffer.Pdf, _ => Task.FromResult(0), CancellationToken.None);

    private string[] Stored() => Directory.Exists(root) ? Directory.GetFiles(root, "*", SearchOption.AllDirectories) : [];

    /// <summary>A transaction whose commit goes well, or breaks with this.</summary>
    private sealed class Commit(Exception? broken = null) : IDbContextTransaction
    {
        public CancellationToken? Token { get; private set; }

        public Guid TransactionId { get; } = Guid.NewGuid();

        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            Token = cancellationToken;
            return broken is null ? Task.CompletedTask : Task.FromException(broken);
        }

        void IDbContextTransaction.Commit() => throw new NotSupportedException();

        public void Rollback() => throw new NotSupportedException();

        public Task RollbackAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class CountingLog : ILogger<UncommittedFiles>
    {
        public int Lines { get; private set; }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Lines++;
    }
}
