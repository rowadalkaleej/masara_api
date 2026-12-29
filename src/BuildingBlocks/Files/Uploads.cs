using System.Globalization;
using System.Text;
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

    /// <summary>The sender's name for the file, without a path or characters nobody sees, and ending in an extension of
    /// what the file is: a PDF called <c>report.html</c> is saved by its readers as <c>report.html.pdf</c>.</summary>
    public static string NameFor(string fileName, string contentType, int maxLength)
    {
        string name = string.Concat(fileName[(fileName.LastIndexOfAny(['/', '\\']) + 1)..].EnumerateRunes().Where(IsSeen));
        string extension = Path.GetExtension(name);
        string expected = "." + ImageContentSniffer.ExtensionFor(contentType);
        bool fits = extension.Equals(expected, StringComparison.OrdinalIgnoreCase)
            || contentType == ImageContentSniffer.Jpeg && extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
        string stem = (fits ? name[..^extension.Length] : name).Trim();
        extension = fits ? extension : expected;

        int longest = maxLength - extension.Length;
        if (stem.Length > longest)
        {
            // Never half of a character that takes two.
            stem = stem[..(char.IsHighSurrogate(stem[longest - 1]) ? longest - 1 : longest)];
        }

        return (stem.Length == 0 ? "file" : stem) + extension;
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
        this DbContext db, UncommittedFiles files, byte[] content, string contentType, Action<string> keep, CancellationToken ct) =>
        files.SaveWithAsync(content, contentType, key =>
        {
            keep(key);
            return db.SaveChangesAsync(ct);
        }, ct);

    /// <summary>Not a control character, nor a format character: those can make a name read as another one.</summary>
    private static bool IsSeen(Rune c) => Rune.GetUnicodeCategory(c) is not (UnicodeCategory.Control or UnicodeCategory.Format);
}
