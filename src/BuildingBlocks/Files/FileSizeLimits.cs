namespace BuildingBlocks.Files;

/// <summary>What an uploaded file is, as far as its size goes.</summary>
public enum FileFormat
{
    Image,

    /// <summary>A PDF, a Word document or an Excel workbook.</summary>
    Document,
    Audio,
    Video,
}

/// <summary>What one uploaded file is by its first bytes, and how large it can be. The one place for the files of a message and those of a session.</summary>
public static class FileSizeLimits
{
    public const long ImageMaxBytes = 5 * MB;
    public const long DocumentMaxBytes = 10 * MB;
    public const long AudioMaxBytes = 20 * MB;
    public const long VideoMaxBytes = 50 * MB;

    /// <summary>The bytes that <see cref="Detect"/> needs.</summary>
    public const int HeaderLength = MediaContentSniffer.HeaderLength;

    private const long MB = 1024 * 1024;

    public static long MaxBytes(FileFormat format) => format switch
    {
        FileFormat.Image => ImageMaxBytes,
        FileFormat.Document => DocumentMaxBytes,
        FileFormat.Audio => AudioMaxBytes,
        FileFormat.Video => VideoMaxBytes,
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };

    /// <summary>An image, a PDF, a sound or a film; null for anything else. A Word document and an Excel workbook take more than the first bytes:
    /// <see cref="OfficeContentSniffer"/> knows them.</summary>
    public static (string ContentType, FileFormat Format)? Detect(ReadOnlySpan<byte> header, string fileName)
    {
        if (ImageContentSniffer.Detect(header) is { } image)
        {
            return (image, FileFormat.Image);
        }

        if (DocumentContentSniffer.Detect(header) is { } pdf)
        {
            return (pdf, FileFormat.Document);
        }

        return MediaContentSniffer.Detect(header, Path.GetExtension(fileName)) is { } media
            ? (media, media.StartsWith("audio/", StringComparison.Ordinal) ? FileFormat.Audio : FileFormat.Video)
            : null;
    }
}
