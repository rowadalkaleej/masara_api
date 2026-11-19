namespace BuildingBlocks.Files;

/// <summary>A stored file opened for reading. The caller disposes <see cref="Content"/>.</summary>
public sealed record StoredFile(Stream Content, string ContentType, long Length);

/// <summary>
/// Stores uploaded files (company/branch logos, profile images) under opaque keys. Entities keep the key,
/// never a path or URL. Callers check size and type (<see cref="ImageContentSniffer"/>) before saving.
/// Release 1: <see cref="LocalDiskFileStorage"/>; an S3-compatible implementation replaces it in production.
/// </summary>
public interface IFileStorage
{
    /// <summary>Saves <paramref name="content"/> and returns its new key.</summary>
    Task<string> SaveAsync(Stream content, string contentType, CancellationToken ct = default);

    /// <summary>The file, or <see langword="null"/> when the key is unknown or malformed.</summary>
    Task<StoredFile?> OpenReadAsync(string key, CancellationToken ct = default);

    Task DeleteAsync(string key, CancellationToken ct = default);
}
