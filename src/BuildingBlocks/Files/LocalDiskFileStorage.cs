using System.Text.RegularExpressions;

namespace BuildingBlocks.Files;

/// <summary>
/// Stores files under a root directory as <c>yyyy/MM/&lt;guid&gt;.&lt;ext&gt;</c>. Keys are validated against
/// that exact shape before touching the disk, so a crafted key cannot escape the root.
/// </summary>
public sealed partial class LocalDiskFileStorage(string rootPath, TimeProvider timeProvider) : IFileStorage
{
    private readonly string root = Path.GetFullPath(rootPath);

    public async Task<string> SaveAsync(Stream content, string contentType, CancellationToken ct = default)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        string key = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{now:yyyy}/{now:MM}/{Guid.CreateVersion7():N}.{ImageContentSniffer.ExtensionFor(contentType)}");
        string path = PathFor(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        try
        {
            await using FileStream file = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            await content.CopyToAsync(file, ct);
        }
        catch
        {
            // Nobody gets the key of a half-written file, so nobody could delete it later.
            File.Delete(path);
            throw;
        }

        return key;
    }

    public Task<StoredFile?> OpenReadAsync(string key, CancellationToken ct = default)
    {
        if (!IsValidKey(key) || !File.Exists(PathFor(key)))
        {
            return Task.FromResult<StoredFile?>(null);
        }

        FileStream stream = new(PathFor(key), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        string contentType = ImageContentSniffer.ContentTypeForExtension(key[(key.LastIndexOf('.') + 1)..])!;
        return Task.FromResult<StoredFile?>(new StoredFile(stream, contentType, stream.Length));
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        if (IsValidKey(key))
        {
            File.Delete(PathFor(key));
        }

        return Task.CompletedTask;
    }

    public static bool IsValidKey(string key) => KeyPattern().IsMatch(key);

    private string PathFor(string key) => Path.Combine(root, key.Replace('/', Path.DirectorySeparatorChar));

    [GeneratedRegex(@"^\d{4}/\d{2}/[0-9a-f]{32}\.(png|jpg|webp|pdf|docx|xlsx|mp3|m4a|wav|ogg|weba|mp4|mov|webm)$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();
}
