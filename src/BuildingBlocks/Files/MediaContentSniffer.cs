namespace BuildingBlocks.Files;

/// <summary>
/// Identifies an uploaded sound or film by its first bytes: MP3, M4A, WAV, Ogg (Opus or Vorbis) and WebM sound; MP4,
/// QuickTime and WebM films. An MP4 or WebM container holds either, and its first bytes do not always say which; only
/// then does the file's extension (<c>.m4a</c>, <c>.weba</c>) settle it.
/// </summary>
public static class MediaContentSniffer
{
    public const string Mp3 = "audio/mpeg";
    public const string M4a = "audio/mp4";
    public const string Wav = "audio/wav";
    public const string Ogg = "audio/ogg";
    public const string WebMAudio = "audio/webm";
    public const string Mp4 = "video/mp4";
    public const string QuickTime = "video/quicktime";
    public const string WebM = "video/webm";

    /// <summary>Bytes needed to recognize every supported format.</summary>
    public const int HeaderLength = 64;

    private static readonly byte[] EbmlSignature = [0x1A, 0x45, 0xDF, 0xA3];

    // The brands of an MP4 file. The container also carries images (HEIC, AVIF), so an unknown brand is refused.
    private static readonly string[] Mp4Brands =
        ["isom", "iso2", "iso3", "iso4", "iso5", "iso6", "iso7", "iso8", "iso9", "mp41", "mp42", "avc1", "dash", "MSNV", "M4V "];

    /// <summary>The detected content type, or <see langword="null"/> when the header is not a supported sound or film.</summary>
    public static string? Detect(ReadOnlySpan<byte> header, string? extension)
    {
        if (header.StartsWith("ID3"u8) || IsMp3Frame(header))
        {
            return Mp3;
        }

        if (header.Length >= 12 && header.StartsWith("RIFF"u8) && header[8..12].SequenceEqual("WAVE"u8))
        {
            return Wav;
        }

        // The first page of an Ogg file names the codec right after its 28-byte header.
        if (header.Length >= 28 && header.StartsWith("OggS"u8))
        {
            return header[28..].StartsWith("OpusHead"u8) || header[28..].StartsWith("\u0001vorbis"u8) ? Ogg : null;
        }

        if (header.StartsWith(EbmlSignature))
        {
            return header.IndexOf("webm"u8) < 0 ? null : Has(extension, ".weba") ? WebMAudio : WebM;
        }

        return header.Length >= 12 && header[4..8].SequenceEqual("ftyp"u8)
            ? OfBrand(System.Text.Encoding.ASCII.GetString(header[8..12]), extension)
            : null;
    }

    private static string? OfBrand(string brand, string? extension) => brand switch
    {
        "M4A " or "M4B " => M4a,
        "qt  " => QuickTime,
        _ when Mp4Brands.Contains(brand, StringComparer.Ordinal) => Has(extension, ".m4a") ? M4a : Mp4,
        _ => null,
    };

    private static bool Has(string? extension, string expected) => string.Equals(extension, expected, StringComparison.OrdinalIgnoreCase);

    /// <summary>An MPEG layer III frame header with no reserved value, for an MP3 file without tags.</summary>
    private static bool IsMp3Frame(ReadOnlySpan<byte> header) =>
        header.Length >= 4 && header[0] == 0xFF && (header[1] & 0xE0) == 0xE0
        && (header[1] & 0x18) != 0x08 && (header[1] & 0x06) == 0x02
        && (header[2] & 0xF0) is not (0x00 or 0xF0) && (header[2] & 0x0C) != 0x0C;
}
