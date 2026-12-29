namespace BuildingBlocks.Files;

/// <summary>Tells an Excel workbook (.xlsx) from any other file, by <see cref="OfficeContentSniffer"/>.</summary>
public static class WorkbookContentSniffer
{
    public const string Xlsx = OfficeContentSniffer.Xlsx;

    public static bool IsWorkbook(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        using MemoryStream content = new(file, writable: false);
        return OfficeContentSniffer.Detect(content) == Xlsx;
    }
}
