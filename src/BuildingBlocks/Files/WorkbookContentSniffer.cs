using System.IO.Compression;
using System.Xml;

namespace BuildingBlocks.Files;

/// <summary>
/// Tells an Excel workbook (.xlsx) from any other zip file by what the package says its main part is, as Excel does. A Word
/// document, a workbook with macros and a renamed archive are not one; nor is a workbook with a password, which is not a zip
/// file. The file is untrusted: only two small parts of it are unpacked, and what is read of them is limited.
/// </summary>
public static class WorkbookContentSniffer
{
    public const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private const string MainPart = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";
    private const int MaxPartLength = 1_000_000;

    public static bool IsWorkbook(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (!file.AsSpan().StartsWith("PK\x03\x04"u8))
        {
            return false;
        }

        try
        {
            using ZipArchive zip = new(new MemoryStream(file, writable: false), ZipArchiveMode.Read);
            return zip.GetEntry("_rels/.rels") is { } relationships && zip.GetEntry("[Content_Types].xml") is { } types
                && MainPartOf(relationships) is { } main && zip.GetEntry(main) is not null
                && string.Equals(TypeOf(main, types), MainPart, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is InvalidDataException or XmlException or NotSupportedException or EndOfStreamException)
        {
            return false;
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
