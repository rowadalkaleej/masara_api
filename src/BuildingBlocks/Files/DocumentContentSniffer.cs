namespace BuildingBlocks.Files;

/// <summary>
/// Identifies an uploaded document (a diagnosis report, an audiogram) by its first bytes: PDF, or one of the images
/// of <see cref="ImageContentSniffer"/> (diagnosis plan DX7). A renamed executable is refused.
/// </summary>
public static class DocumentContentSniffer
{
    public const string Pdf = "application/pdf";

    public const int HeaderLength = ImageContentSniffer.HeaderLength;

    private static readonly byte[] PdfSignature = "%PDF-"u8.ToArray();

    public static string? Detect(ReadOnlySpan<byte> header) =>
        header.StartsWith(PdfSignature) ? Pdf : ImageContentSniffer.Detect(header) is { } image && image != ImageContentSniffer.WebP ? image : null;
}
