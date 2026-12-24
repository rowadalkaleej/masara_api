using BuildingBlocks.Files;
using BuildingBlocks.Jobs;
using Diagnosis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Diagnosis.Application.Features.Retirement;

/// <summary>
/// Deletes the attachment files of the first Diagnosis design, whose keys migration <c>RetireOldDiagnosis</c> kept in
/// <c>diagnosis.retired_files</c>. A key goes once its file is gone, a file that cannot be deleted is tried again on
/// the next run, and the table goes with the last key. After that, and on a database that never had attachments, the
/// job does nothing. One-off: remove it once every database has run it.
/// </summary>
internal sealed partial class RetiredFilesJob(DiagnosisDbContext db, IFileStorage files, ILogger<RetiredFilesJob> logger) : IPeriodicJob
{
    public string Name => "diagnosis.retired-files";

    public async Task RunAsync(CancellationToken ct)
    {
        if (!await db.Database.SqlQuery<bool>($"SELECT to_regclass('diagnosis.retired_files') IS NOT NULL AS \"Value\"").SingleAsync(ct))
        {
            return;
        }

        List<string> keys = await db.Database.SqlQuery<string>($"SELECT \"StorageKey\" AS \"Value\" FROM diagnosis.retired_files").ToListAsync(ct);
        int failed = 0;
        foreach (string key in keys)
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
                // One file that cannot be deleted does not hold back the others.
                failed++;
                LogNotDeleted(logger, key, ex);
                continue;
            }

            await db.Database.ExecuteSqlAsync($"DELETE FROM diagnosis.retired_files WHERE \"StorageKey\" = {key}", ct);
        }

        if (failed == 0)
        {
            await db.Database.ExecuteSqlAsync($"DROP TABLE IF EXISTS diagnosis.retired_files", ct);
        }

        LogDeleted(logger, keys.Count - failed, failed);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Retired diagnosis file {Key} could not be deleted; it is tried again on the next run.")]
    private static partial void LogNotDeleted(ILogger logger, string key, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted {Deleted} retired diagnosis files; {Failed} left.")]
    private static partial void LogDeleted(ILogger logger, int deleted, int failed);
}
