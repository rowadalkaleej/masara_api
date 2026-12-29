using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using BuildingBlocks.Behaviors;
using BuildingBlocks.DomainEvents;
using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SharedKernel;

namespace BuildingBlocks.UnitTests;

/// <summary>What a command leaves for after its commit is dropped when it does not get that far, so that the next commit in the same scope does not run it.</summary>
public sealed class AfterCommitTests : IDisposable
{
    private readonly AfterCommit afterCommit = new(NullLogger<AfterCommit>.Instance);
    private readonly OutboxSignal signal = new();
    private readonly EmptyContext db = new(new DbContextOptionsBuilder<EmptyContext>().UseNpgsql(new Connection()).Options);
    private readonly List<string> done = [];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACommandThatThrows_LeavesNothingToTheNextOne(bool hasAnswer)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(hasAnswer, () =>
        {
            afterCommit.Add(() => done.Add("of the one that threw"));
            throw new InvalidOperationException();
        }));

        await RunAsync(hasAnswer, () => afterCommit.Add(() => done.Add("of the next one")));

        Assert.Equal(["of the next one"], done);
    }

    [Fact]
    public async Task AHandlerOfAnEventThatThrows_LeavesNothingToTheNextCommand()
    {
        InboxDedupeDecorator<EmptyContext, Happened> handler = new(new Throws(afterCommit, done), Dispatcher(), db, signal, afterCommit);
        await Assert.ThrowsAsync<BrokenException>(() => handler.HandleAsync(new Happened(Guid.NewGuid(), DateTimeOffset.UnixEpoch), CancellationToken.None));

        await RunAsync(hasAnswer: false, () => { });

        Assert.Empty(done);
    }

    public void Dispose()
    {
        db.Dispose();
        signal.Dispose();
    }

    private async Task RunAsync(bool hasAnswer, Action work)
    {
        if (hasAnswer)
        {
            await new DomainEventDispatchDecorator<EmptyContext>.CommandHandler<Ask, int>(new Asked(work), Dispatcher(), db, signal, afterCommit).HandleAsync(new Ask());
        }
        else
        {
            await new DomainEventDispatchDecorator<EmptyContext>.CommandHandler<Do>(new Done(work), Dispatcher(), db, signal, afterCommit).HandleAsync(new Do());
        }
    }

    private DomainEventDispatcher<EmptyContext> Dispatcher() => new(
        db, new DomainEventQueue(), new ServiceCollection().BuildServiceProvider(), NullLogger<DomainEventDispatcher<EmptyContext>>.Instance);

    private sealed record Ask : ICommand<int>;

    private sealed record Do : ICommand;

    private sealed record Happened(Guid EventId, DateTimeOffset OccurredAtUtc) : IIntegrationEvent;

    private sealed class Asked(Action work) : ICommandHandler<Ask, int>
    {
        public Task<Result<int>> HandleAsync(Ask command, CancellationToken ct = default)
        {
            work();
            return Task.FromResult(Result.Success(1));
        }
    }

    private sealed class Done(Action work) : ICommandHandler<Do>
    {
        public Task<Result> HandleAsync(Do command, CancellationToken ct = default)
        {
            work();
            return Task.FromResult(Result.Success());
        }
    }

    private sealed class Throws(AfterCommit afterCommit, List<string> done) : IIntegrationEventHandler<Happened>
    {
        public Task HandleAsync(Happened e, CancellationToken ct)
        {
            afterCommit.Add(() => done.Add("of the event"));
            throw new BrokenException();
        }
    }

    /// <summary>Nothing else throws it, so the handler was reached.</summary>
    private sealed class BrokenException : Exception;

    private sealed class EmptyContext(DbContextOptions<EmptyContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<InboxMessage>().HasKey(m => new { m.EventId, m.HandlerName });
    }

    /// <summary>A database in which nothing is stored, and whose transactions always go well.</summary>
    private sealed class Connection : DbConnection
    {
        private ConnectionState state = ConnectionState.Closed;

        [AllowNull]
        public override string ConnectionString { get; set; } = "Host=none";

        public override string Database => "none";

        public override string DataSource => "none";

        public override string ServerVersion => "18.0";

        public override ConnectionState State => state;

        public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

        public override void Close() => state = ConnectionState.Closed;

        public override void Open() => state = ConnectionState.Open;

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new Transaction(this);

        protected override DbCommand CreateDbCommand() => new Command();
    }

    private sealed class Transaction(DbConnection connection) : DbTransaction
    {
        private DbConnection? running = connection;

        public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

        protected override DbConnection? DbConnection => running;

        public override void Commit() => running = null;

        public override void Rollback() => running = null;
    }

    /// <summary>Finds no row.</summary>
    private sealed class Command : DbCommand
    {
        [AllowNull]
        public override string CommandText { get; set; } = "";

        public override int CommandTimeout { get; set; }

        public override CommandType CommandType { get; set; }

        public override bool DesignTimeVisible { get; set; }

        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection { get; set; }

        protected override DbParameterCollection DbParameterCollection { get; } = new Npgsql.NpgsqlCommand().Parameters;

        protected override DbTransaction? DbTransaction { get; set; }

        public override void Cancel()
        {
        }

        public override int ExecuteNonQuery() => 0;

        public override object? ExecuteScalar() => null;

        public override void Prepare()
        {
        }

        protected override DbParameter CreateDbParameter() => new Npgsql.NpgsqlParameter();

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            DataTable none = new();
            none.Columns.Add("found", typeof(bool));
            none.Rows.Add(false);
            return none.CreateDataReader();
        }
    }
}
