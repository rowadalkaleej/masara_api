using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace BuildingBlocks.Files;

/// <summary>How a module keeps an uploaded document about a student: the content through <see cref="IFileStorage"/>, its key on a row,
/// and a log of who opened it.</summary>
public static class Uploads
{
    /// <summary>The sender's name for the file, without a path, or <paramref name="unnamed"/> when it has none.</summary>
    public static string NameOf(string? fileName, string unnamed, int maxLength)
    {
        string name = Path.GetFileName(fileName ?? string.Empty).Trim();
        return name.Length == 0 ? unnamed : name[..Math.Min(name.Length, maxLength)];
    }

    /// <summary>The type of an uploaded document, read from its content.</summary>
    public static Result<string> DocumentTypeOf(byte[] content, int maxBytes, Error tooLarge, Error wrongType) =>
        content.Length > maxBytes ? tooLarge
            : DocumentContentSniffer.Detect(content.AsSpan(0, Math.Min(content.Length, DocumentContentSniffer.HeaderLength))) is { } type ? type
            : wrongType;

    /// <summary>The stored content for the one who may open it, null when the storage does not have it. The log is written
    /// first: without it nothing is served. The command that finds no file fails, which takes the log entry back with its
    /// transaction.</summary>
    /// <param name="opening">The row of the log.</param>
    public static async Task<Stream?> OpenLoggedAsync(this DbContext db, IFileStorage files, object opening, string storageKey, CancellationToken ct)
    {
        db.Add(opening);
        await db.SaveChangesAsync(ct);
        return (await files.OpenReadAsync(storageKey, ct))?.Content;
    }

    /// <summary>Stores the content, lets <paramref name="keep"/> put its key on a row and saves.</summary>
    public static Task SaveWithFileAsync(
        this DbContext db, IFileStorage files, byte[] content, string contentType, Action<string> keep, CancellationToken ct) =>
        files.SaveWithAsync(content, contentType, key =>
        {
            keep(key);
            return db.SaveChangesAsync(ct);
        }, ct);

    /// <summary>Stores the content and lets <paramref name="save"/> save its key on a row. The file is deleted again when that fails,
    /// because then nothing knows its key.</summary>
    public static async Task<T> SaveWithAsync<T>(
        this IFileStorage files, byte[] content, string contentType, Func<string, Task<T>> save, CancellationToken ct)
    {
        using MemoryStream stream = new(content, writable: false);
        string key = await files.SaveAsync(stream, contentType, ct);
        try
        {
            return await save(key);
        }
        catch
        {
            await files.DeleteAsync(key, CancellationToken.None);
            throw;
        }
    }
}
