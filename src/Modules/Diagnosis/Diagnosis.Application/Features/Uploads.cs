using BuildingBlocks.Files;
using Diagnosis.Infrastructure.Persistence;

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
