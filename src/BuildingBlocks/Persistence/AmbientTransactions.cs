using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;

namespace BuildingBlocks.Persistence;

/// <summary>
/// One transaction for a whole command, across modules (review fix H1). Every module's <see cref="DbContext"/> in a
/// request scope shares one connection (<see cref="ScopedDbConnection"/>). The command decorator begins the
/// transaction on its own module's context and records it here against that connection; any other module's context
/// that saves during the command (for example Identity creating a parent account for a student registration) joins
/// it through <see cref="AmbientTransactionInterceptor"/> instead of committing on its own. So a command that fails
/// leaves nothing behind in any module.
/// </summary>
public static class AmbientTransactions
{
    private static readonly ConditionalWeakTable<DbConnection, DbTransaction> Running = new();

    /// <summary>Begins the command's transaction on <paramref name="context"/>, or, when one is already running on
    /// the shared connection (a command run inside another), joins it and returns null: the outer command commits.</summary>
    public static async Task<IDbContextTransaction?> BeginOrJoinAsync(DbContext context, CancellationToken ct)
    {
        DbConnection connection = context.Database.GetDbConnection();
        if (Current(connection) is { } running)
        {
            await JoinAsync(context, running, ct);
            return null;
        }

        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(ct);
        Running.AddOrUpdate(connection, transaction.GetDbTransaction());
        return transaction;
    }

    /// <summary>Forgets the transaction once it has committed or rolled back.</summary>
    public static void Release(DbContext context) => Running.Remove(context.Database.GetDbConnection());

    /// <summary>Points <paramref name="context"/> at the running transaction of its connection, if any, and drops a
    /// finished one it still holds.</summary>
    public static async Task EnlistAsync(DbContext context, CancellationToken ct)
    {
        DbTransaction? held = context.Database.CurrentTransaction?.GetDbTransaction();
        if (held is not null && IsFinished(held))
        {
            await context.Database.UseTransactionAsync(null, ct);
            held = null;
        }

        if (held is null && Current(context.Database.GetDbConnection()) is { } running)
        {
            await JoinAsync(context, running, ct);
        }
    }

    private static DbTransaction? Current(DbConnection connection) =>
        Running.TryGetValue(connection, out DbTransaction? transaction) && !IsFinished(transaction) ? transaction : null;

    /// <summary>One that was disposed too, which the driver does not let anyone ask for its connection. A context holds such a one when an
    /// earlier handler of the same event used it.</summary>
    private static bool IsFinished(DbTransaction transaction)
    {
        try
        {
            return transaction.Connection is null;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    private static async Task JoinAsync(DbContext context, DbTransaction running, CancellationToken ct)
    {
        if (context.Database.CurrentTransaction?.GetDbTransaction() != running)
        {
            await context.Database.UseTransactionAsync(running, ct);
        }
    }
}

/// <summary>Makes a context join the command's running transaction before it saves (see <see cref="AmbientTransactions"/>).
/// A singleton with no state, like the audit interceptor, so EF's options hash stays stable.</summary>
public sealed class AmbientTransactionInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is { } context)
        {
            AmbientTransactions.EnlistAsync(context, CancellationToken.None).GetAwaiter().GetResult();
        }

        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } context)
        {
            await AmbientTransactions.EnlistAsync(context, cancellationToken);
        }

        return result;
    }
}

/// <summary>The request scope's one database connection, shared by every module's context (see
/// <see cref="AmbientTransactions"/>). Disposed with the scope.</summary>
public sealed class ScopedDbConnection(string connectionString) : IAsyncDisposable, IDisposable
{
    public DbConnection Connection { get; } = new Npgsql.NpgsqlConnection(connectionString);

    public void Dispose() => Connection.Dispose();

    public ValueTask DisposeAsync() => Connection.DisposeAsync();
}
