using System.IO.Compression;
using System.Xml;

namespace BuildingBlocks.Files;

/// <summary>
/// Tells a Word document (.docx) and an Excel workbook (.xlsx) from any other zip file by what the package says its main part
/// is, as Word and Excel do. One with macros and a renamed archive are neither; nor is one with a password, which is not a zip
/// file, or one of the old formats (.doc, .xls). The file is untrusted: only two small parts of it are unpacked, and what is
/// read of them is limited.
/// </summary>
public static class OfficeContentSniffer
{
    public const string Docx = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    public const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private const string MacroPart = "vbaProject.bin";
    private const int MaxPartLength = 1_000_000;

    /// <summary>The detected content type, or <see langword="null"/> when it is neither.</summary>
    /// <param name="file">One that can be read again from the start. It stays open.</param>
    public static string? Detect(Stream file)
    {
        ArgumentNullException.ThrowIfNull(file);
        Span<byte> start = stackalloc byte[4];
        file.Position = 0;
        if (file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) < start.Length || !start.SequenceEqual("PK\x03\x04"u8))
        {
            return null;
        }

        try
        {
            using ZipArchive zip = new(file, ZipArchiveMode.Read, leaveOpen: true);
            return zip.GetEntry("_rels/.rels") is { } relationships && zip.GetEntry("[Content_Types].xml") is { } types
                && MainPartOf(relationships) is { } main && zip.GetEntry(main) is not null
                && !zip.Entries.Any(e => e.Name.Equals(MacroPart, StringComparison.OrdinalIgnoreCase))
                    ? Array.Find([Docx, Xlsx], t => $"{t}.main+xml".Equals(TypeOf(main, types), StringComparison.OrdinalIgnoreCase))
                    : null;
        }
        catch (Exception e) when (e is InvalidDataException or XmlException or NotSupportedException or EndOfStreamException)
        {
            return null;
        }
    }

    private static string? MainPartOf(ZipArchiveEntry relationships)
    {
        using XmlReader reader = Open(relationships);
        while (reader.Read())
        {
            // The strict variant of the format has another address with the same end.
            if (IsElement(reader, "Relationship") && reader.GetAttribute("Type")?.EndsWith("/relationships/officeDocument", StringComparison.Ordinal) == true)
            {
                return reader.GetAttribute("Target")?.TrimStart('/');
            }
        }

        return null;
    }

    /// <summary>The type stated for the part itself, or else the one for its extension.</summary>
    private static string? TypeOf(string part, ZipArchiveEntry types)
    {
        string? byExtension = null;
        using XmlReader reader = Open(types);
        while (reader.Read())
        {
            if (IsElement(reader, "Override") && string.Equals(reader.GetAttribute("PartName")?.TrimStart('/'), part, StringComparison.OrdinalIgnoreCase))
            {
                return reader.GetAttribute("ContentType");
            }

            if (IsElement(reader, "Default")
                && string.Equals("." + reader.GetAttribute("Extension"), Path.GetExtension(part), StringComparison.OrdinalIgnoreCase))
            {
                byExtension = reader.GetAttribute("ContentType");
            }
        }

        return byExtension;
    }

    private static XmlReader Open(ZipArchiveEntry part) => XmlReader.Create(part.Open(), new XmlReaderSettings
    {
        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxPartLength, CloseInput = true,
    });

    private static bool IsElement(XmlReader reader, string name) => reader.NodeType == XmlNodeType.Element && reader.LocalName == name;
}
