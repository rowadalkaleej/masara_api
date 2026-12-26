using BuildingBlocks.Files;
using Diagnosis.Infrastructure.Persistence;
using SharedKernel;

namespace Diagnosis.Application.Features;

/// <summary>How this module keeps an uploaded file: the content through <see cref="IFileStorage"/>, its key on a row.</summary>
internal static class Uploads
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
    public static async Task<Stream?> OpenLoggedAsync(
        this DiagnosisDbContext db, IFileStorage files, object opening, string storageKey, CancellationToken ct)
    {
        db.Add(opening);
        await db.SaveChangesAsync(ct);
        return (await files.OpenReadAsync(storageKey, ct))?.Content;
    }

    /// <summary>Stores the content, lets <paramref name="keep"/> put its key on a row and saves. The file is deleted again
    /// when that fails, because then nothing knows its key.</summary>
    public static async Task SaveWithFileAsync(
        this DiagnosisDbContext db, IFileStorage files, byte[] content, string contentType, Action<string> keep, CancellationToken ct)
    {
        using MemoryStream stream = new(content, writable: false);
        string key = await files.SaveAsync(stream, contentType, ct);
        try
        {
            keep(key);
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await files.DeleteAsync(key, CancellationToken.None);
            throw;
        }
    }
}
