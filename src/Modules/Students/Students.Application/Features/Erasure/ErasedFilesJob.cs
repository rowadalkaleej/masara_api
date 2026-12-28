using BuildingBlocks.Files;
using BuildingBlocks.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Erasure;

/// <summary>Deletes the files of erased students.</summary>
internal sealed partial class ErasedFileWrites(StudentsDbContext db, IFileStorage files, ILogger<ErasedFileWrites> logger)
{
    /// <summary>One that cannot be deleted stays on the list, and does not hold back the others.</summary>
    public async Task DeleteWaitingAsync(CancellationToken ct)
    {
        foreach (string key in await db.FilesToDelete.Select(f => f.StorageKey).ToListAsync(ct))
        {
            try
            {
                await files.DeleteAsync(key, ct);
            }
            catch (DirectoryNotFoundException)
            {
                // Already gone, with its whole month folder.
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogNotDeleted(logger, key, ex);
                continue;
            }

            await db.FilesToDelete.Where(f => f.StorageKey == key).ExecuteDeleteAsync(ct);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "File {Key} of an erased student could not be deleted; it is tried again on the next run.")]
    private static partial void LogNotDeleted(ILogger logger, string key, Exception exception);
}

/// <summary>Tries the files again that could not be deleted right after the erasure.</summary>
internal sealed class ErasedFilesJob(ErasedFileWrites files) : IPeriodicJob
{
    public string Name => "students.erased-files";

    public Task RunAsync(CancellationToken ct) => files.DeleteWaitingAsync(ct);
}
