using BuildingBlocks;
using BuildingBlocks.Jobs;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SharedKernel;
using Students.Domain;
using Students.Infrastructure.Erasure;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Erasure;

/// <summary>
/// Keeps the platform closed while a student of the erasure ledger is in the database, and erases those again whom a restored backup brought back.
/// <para>One host at a time: the lock is held by a transaction of its own that does nothing else, so that each student is erased in one of theirs.</para>
/// </summary>
internal sealed partial class RestoredBackupWrites(StudentsDbContext db, IServiceScopeFactory scopes, PlatformGate gate, ILogger<RestoredBackupWrites> logger)
{
    private const string OneHost = "students.restored_backup";

    /// <summary>For the start: it erases nobody, and does not wait for another host. Then the platform is still closed.</summary>
    public Task OpenIfNobodyIsBackAsync(CancellationToken ct) => GuardAsync(async () =>
    {
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        if (await db.Database.TryLockAsync(OneHost, Guid.Empty, ct))
        {
            IReadOnlyList<RestoredStudent> back = await FindRestoredAsync(ct);
            if (back.Count == 0)
            {
                gate.Open();
            }
            else
            {
                CloseFor(back);
            }
        }
    }, ct);

    /// <summary>Closes the platform when somebody is back, erases them again, and opens it.</summary>
    public Task EraseWhoIsBackAsync(CancellationToken ct) => GuardAsync(async () =>
    {
        // The other host can take many minutes.
        db.Database.SetCommandTimeout(TimeSpan.Zero);
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.LockAsync(OneHost, Guid.Empty, ct);
        IReadOnlyList<RestoredStudent> back = await FindRestoredAsync(ct);
        if (back.Count > 0)
        {
            CloseFor(back);
            int failed = 0;
            foreach (RestoredStudent student in back)
            {
                failed += await TryEraseAsync(student, ct) ? 0 : 1;
            }

            if (failed > 0)
            {
                gate.Close($"A backup was restored. Erased students who could not be erased again yet: {failed}. It is tried again.");
                return;
            }

            LogErasedAgain(logger, back.Count);
        }

        gate.Open();
    }, ct);

    private async Task<IReadOnlyList<RestoredStudent>> FindRestoredAsync(CancellationToken ct)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        ErasureLedgerWrites writes = scope.ServiceProvider.GetRequiredService<ErasureLedgerWrites>();
        await writes.MakeOnceAsync(ct);
        await scope.ServiceProvider.GetRequiredService<ErasureLedger>().RemoveExpiredAsync(ct);
        await writes.SettleAsync(ct);
        return await writes.FindRestoredAsync(ct);
    }

    private async Task<bool> TryEraseAsync(RestoredStudent student, CancellationToken ct)
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            Result erased = await scope.ServiceProvider.GetRequiredService<ICommandHandler<EraseRestoredStudentCommand>>()
                .HandleAsync(new EraseRestoredStudentCommand(student), ct);
            if (erased.IsSuccess || erased.Error == StudentsErrors.StudentNotFound)
            {
                return true;
            }

            LogNotErased(logger, student.StudentId, erased.Error.Code);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Not the exception itself: what the database says can repeat the data.
            LogNotErased(logger, student.StudentId, KindOf(ex));
        }

        return false;
    }

    private async Task GuardAsync(Func<Task> compare, CancellationToken ct)
    {
        try
        {
            await compare();
        }
        catch (ErasureLedgerException ex)
        {
            gate.Close(ex.Message);
            LogClosed(logger, ex.Message, ex.Ids ?? "none", ex.InnerException is null ? "none" : KindOf(ex.InnerException));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // The database did not answer, which says nothing of a restore. A platform that is open stays so until the next comparison.
            LogNotCompared(logger, KindOf(ex));
            if (!gate.IsOpen)
            {
                gate.Close("The erasure ledger could not be compared with the database yet. It is tried again.");
            }
        }
    }

    private void CloseFor(IReadOnlyList<RestoredStudent> back)
    {
        gate.Close($"A backup was restored. Erased students who are erased again first: {back.Count}.");
        LogBack(logger, string.Join(", ", back.Select(s => s.StudentId)));
    }

    private static string KindOf(Exception ex) => ex.InnerException is { } inner ? $"{ex.GetType().Name}, {inner.GetType().Name}" : ex.GetType().Name;

    [LoggerMessage(Level = LogLevel.Error, Message = "The platform is closed. {Because} Ids: {Ids}. Problem: {Problem}")]
    private static partial void LogClosed(ILogger logger, string because, string ids, string problem);

    [LoggerMessage(Level = LogLevel.Error, Message = "The erasure ledger could not be compared with the database: {Problem}")]
    private static partial void LogNotCompared(ILogger logger, string problem);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The platform is closed. A backup was restored, and these students are erased again first: {Ids}")]
    private static partial void LogBack(ILogger logger, string ids);

    [LoggerMessage(Level = LogLevel.Error, Message = "Student {StudentId} could not be erased again: {Problem}")]
    private static partial void LogNotErased(ILogger logger, Guid studentId, string problem);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A backup was restored. Students who were erased again: {Count}.")]
    private static partial void LogErasedAgain(ILogger logger, int count);
}

/// <summary>At the start. The comparison ends before the host listens, so a usual start is open from the first request. The erasing goes on behind it.</summary>
internal sealed class RestoredBackupStart(IServiceScopeFactory scopes, PlatformGate gate) : BackgroundService
{
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await RunAsync(w => w.OpenIfNobodyIsBackAsync(cancellationToken));
        await base.StartAsync(cancellationToken);
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        gate.IsOpen ? Task.CompletedTask : RunAsync(w => w.EraseWhoIsBackAsync(stoppingToken));

    private async Task RunAsync(Func<RestoredBackupWrites, Task> run)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        await run(scope.ServiceProvider.GetRequiredService<RestoredBackupWrites>());
    }
}

/// <summary>Finds a restore while the API runs, tries again what failed, and takes the entries out of the ledger that no backup needs any more.</summary>
internal sealed class ErasureLedgerJob(RestoredBackupWrites writes) : IPeriodicJob
{
    public string Name => "students.erasure-ledger";

    public bool RunsWhileClosed => true;

    public Task RunAsync(CancellationToken ct) => writes.EraseWhoIsBackAsync(ct);
}
