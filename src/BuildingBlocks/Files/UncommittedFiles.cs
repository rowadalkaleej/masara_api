using BuildingBlocks.Behaviors;
using Microsoft.Extensions.Logging;

namespace BuildingBlocks.Files;

/// <summary>
/// Stores the files that a command puts on a row. They are the request's until the command commits: when the request ends and it is certain
/// that no row has their key, they are deleted here. When nobody can tell whether the command was committed, they stay: a file without a row
/// does less harm than a row without its file. Nobody has to ask for it. Scoped to the request.
/// </summary>
public sealed partial class UncommittedFiles(IFileStorage storage, AfterCommit afterCommit, ILogger<UncommittedFiles> logger) : IAsyncDisposable
{
    private readonly List<string> uncommitted = [];

    /// <returns>The key of the file.</returns>
    public async Task<string> SaveAsync(Stream content, string contentType, CancellationToken ct)
    {
        string key = await storage.SaveAsync(content, contentType, ct);
        uncommitted.Add(key);
        afterCommit.Watch(isCommitted =>
        {
            if (uncommitted.Remove(key) && !isCommitted)
            {
                LogKept(logger, key);
            }
        });
        return key;
    }

    /// <summary>Stores the content and lets <paramref name="save"/> save its key on a row. When that fails the file is deleted at once.</summary>
    public async Task<T> SaveWithAsync<T>(Stream content, string contentType, Func<string, Task<T>> save, CancellationToken ct)
    {
        string key = await SaveAsync(content, contentType, ct);
        try
        {
            return await save(key);
        }
        catch
        {
            await DeleteAsync(key);
            throw;
        }
    }

    /// <summary>The same for a content that is held in memory.</summary>
    public async Task<T> SaveWithAsync<T>(byte[] content, string contentType, Func<string, Task<T>> save, CancellationToken ct)
    {
        using MemoryStream stream = new(content, writable: false);
        return await SaveWithAsync(stream, contentType, save, ct);
    }

    /// <summary>The end of the request.</summary>
    public async ValueTask DisposeAsync()
    {
        foreach (string key in uncommitted.ToArray())
        {
            await DeleteAsync(key);
        }
    }

    private async Task DeleteAsync(string key)
    {
        uncommitted.Remove(key);
        try
        {
            await storage.DeleteAsync(key, CancellationToken.None);
        }
        catch (Exception ex)
        {
            LogNotDeleted(logger, ex, key);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Nobody can tell whether the command of the file {Key} was committed, so the file stays.")]
    private static partial void LogKept(ILogger logger, string key);

    [LoggerMessage(Level = LogLevel.Error, Message = "The file {Key} of a command that was not committed could not be deleted.")]
    private static partial void LogNotDeleted(ILogger logger, Exception ex, string key);
}
