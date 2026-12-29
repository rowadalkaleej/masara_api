namespace BuildingBlocks.Files;

/// <summary>
/// Identifies an image by its first bytes, never by file name or the client's declared type, so a
/// renamed script cannot be stored as a "logo". Supports the formats the UI accepts: PNG, JPEG, WebP.
/// </summary>
public static class ImageContentSniffer
{
    public const string Png = "image/png";
    public const string Jpeg = "image/jpeg";
    public const string WebP = "image/webp";

    /// <summary>Bytes needed to recognize every supported format.</summary>
    public const int HeaderLength = 12;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] RiffSignature = "RIFF"u8.ToArray();
    private static readonly byte[] WebPSignature = "WEBP"u8.ToArray();

    /// <summary>The detected content type, or <see langword="null"/> when the header is not a supported image.</summary>
    public static string? Detect(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith(PngSignature))
        {
            return Png;
        }

        if (header.StartsWith(JpegSignature))
        {
            return Jpeg;
        }

        return header.Length >= HeaderLength && header.StartsWith(RiffSignature) && header[8..12].SequenceEqual(WebPSignature)
            ? WebP
            : null;
    }

    public static string ExtensionFor(string contentType) => contentType switch
    {
        Png => "png",
        Jpeg => "jpg",
        WebP => "webp",
        DocumentContentSniffer.Pdf => "pdf",
        OfficeContentSniffer.Docx => "docx",
        OfficeContentSniffer.Xlsx => "xlsx",
        MediaContentSniffer.Mp3 => "mp3",
        MediaContentSniffer.M4a => "m4a",
        MediaContentSniffer.Wav => "wav",
        MediaContentSniffer.Ogg => "ogg",
        MediaContentSniffer.WebMAudio => "weba",
        MediaContentSniffer.Mp4 => "mp4",
        MediaContentSniffer.QuickTime => "mov",
        MediaContentSniffer.WebM => "webm",
        _ => throw new ArgumentException($"Unsupported content type '{contentType}'.", nameof(contentType)),
    };

    public static string? ContentTypeForExtension(string extension) => extension switch
    {
        "png" => Png,
        "jpg" => Jpeg,
        "webp" => WebP,
        "pdf" => DocumentContentSniffer.Pdf,
        "docx" => OfficeContentSniffer.Docx,
        "xlsx" => OfficeContentSniffer.Xlsx,
        "mp3" => MediaContentSniffer.Mp3,
        "m4a" => MediaContentSniffer.M4a,
        "wav" => MediaContentSniffer.Wav,
        "ogg" => MediaContentSniffer.Ogg,
        "weba" => MediaContentSniffer.WebMAudio,
        "mp4" => MediaContentSniffer.Mp4,
        "mov" => MediaContentSniffer.QuickTime,
        "webm" => MediaContentSniffer.WebM,
        _ => null,
    };
}
