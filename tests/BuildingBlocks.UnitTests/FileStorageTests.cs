using System.IO.Compression;
using System.Text;
using BuildingBlocks.Files;

namespace BuildingBlocks.UnitTests;

public sealed class FileStorageTests : IDisposable
{
    private static readonly byte[] PngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D];
    private readonly string root = Path.Combine(Path.GetTempPath(), "masara-files-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Sniffer_RecognizesImagesByContent_NotByName()
    {
        Assert.Equal(ImageContentSniffer.Png, ImageContentSniffer.Detect(PngHeader));
        Assert.Equal(ImageContentSniffer.Jpeg, ImageContentSniffer.Detect([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Equal(ImageContentSniffer.WebP, ImageContentSniffer.Detect("RIFF\0\0\0\0WEBP"u8));
        Assert.Null(ImageContentSniffer.Detect("<script>alert(1)</script>"u8));
        Assert.Null(ImageContentSniffer.Detect([]));
    }

    [Fact]
    public void DocumentSniffer_AcceptsPdfAndImages_AndRefusesARenamedExecutable()
    {
        Assert.Equal(DocumentContentSniffer.Pdf, DocumentContentSniffer.Detect("%PDF-1.7\n"u8));
        Assert.Equal(ImageContentSniffer.Png, DocumentContentSniffer.Detect(PngHeader));
        Assert.Equal(ImageContentSniffer.Jpeg, DocumentContentSniffer.Detect([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Null(DocumentContentSniffer.Detect("MZ\x90\0\x03\0\0\0"u8)); // a Windows executable named report.pdf
        Assert.Null(DocumentContentSniffer.Detect("RIFF\0\0\0\0WEBP"u8));
        Assert.Null(DocumentContentSniffer.Detect([]));
    }

    [Fact]
    public void MediaSniffer_RecognizesSoundAndFilmByContent_AndRefusesTheRest()
    {
        Assert.Equal("audio/mpeg", MediaContentSniffer.Detect("ID3\u0004"u8, null));
        Assert.Equal("audio/mpeg", MediaContentSniffer.Detect([0xFF, 0xFB, 0x90, 0x00], null));
        Assert.Equal("audio/wav", MediaContentSniffer.Detect("RIFF\0\0\0\0WAVE"u8, null));
        Assert.Equal("audio/ogg", MediaContentSniffer.Detect([.. "OggS"u8, .. new byte[24], .. "OpusHead"u8], null));
        Assert.Equal("audio/mp4", MediaContentSniffer.Detect("\0\0\0\u0018ftypM4A "u8, ".mp4"));
        Assert.Equal("video/mp4", MediaContentSniffer.Detect("\0\0\0\u0018ftypisom"u8, ".mp4"));
        Assert.Equal("video/quicktime", MediaContentSniffer.Detect("\0\0\0\u0014ftypqt  "u8, ".mov"));
        byte[] webm = [0x1A, 0x45, 0xDF, 0xA3, 0x42, 0x82, 0x84, .. "webm"u8];
        Assert.Equal("video/webm", MediaContentSniffer.Detect(webm, ".webm"));

        // Only a container that holds either is settled by the extension.
        Assert.Equal("audio/mp4", MediaContentSniffer.Detect("\0\0\0\u0018ftypisom"u8, ".M4A"));
        Assert.Equal("audio/webm", MediaContentSniffer.Detect(webm, ".weba"));

        Assert.Null(MediaContentSniffer.Detect("\0\0\0\u0018ftypheic"u8, ".mp4")); // a HEIC image
        Assert.Null(MediaContentSniffer.Detect([.. "OggS"u8, .. new byte[24], .. "\u0000theora"u8], ".ogg"));
        Assert.Null(MediaContentSniffer.Detect([0x1A, 0x45, 0xDF, 0xA3, .. "matroska"u8], ".webm"));
        Assert.Null(MediaContentSniffer.Detect([0xFF, 0xFE, 0x41, 0x00], ".mp3")); // UTF-16 text
        Assert.Null(MediaContentSniffer.Detect(PngHeader, ".mp3"));
        Assert.Null(MediaContentSniffer.Detect("MZ"u8, ".mp3"));
        Assert.Null(MediaContentSniffer.Detect([], ".mp3"));
    }

    [Fact]
    public void WorkbookSniffer_GoesByTheTypeOfTheMainPart_HoweverThePackageStatesIt()
    {
        const string workbook = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";
        const string document = "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml";
        const string transitional = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
        const string strict = "http://purl.oclc.org/ooxml/officeDocument/relationships/officeDocument";

        Assert.True(WorkbookContentSniffer.IsWorkbook(Package($"""<Override PartName="/xl/workbook.xml" ContentType="{workbook}"/>""", transitional)));
        Assert.True(WorkbookContentSniffer.IsWorkbook(Package($"""<Default Extension="xml" ContentType="{workbook}"/>""", strict, "/xl/workbook.xml")));

        Assert.False(WorkbookContentSniffer.IsWorkbook(Package($"""<Override PartName="/xl/workbook.xml" ContentType="{document}"/>""", transitional)));
        Assert.False(WorkbookContentSniffer.IsWorkbook(Package($"""<Override PartName="/xl/other.xml" ContentType="{workbook}"/>""", transitional)));
        Assert.False(WorkbookContentSniffer.IsWorkbook(Package($"""<Override PartName="/xl/gone.xml" ContentType="{workbook}"/>""", transitional, "xl/gone.xml")));
        Assert.False(WorkbookContentSniffer.IsWorkbook(Package("<!not xml", transitional)));
        Assert.False(WorkbookContentSniffer.IsWorkbook("PK\x03\x04 and nothing of a zip file"u8.ToArray()));
        Assert.False(WorkbookContentSniffer.IsWorkbook([]));
    }

    [Fact]
    public void OfficeSniffer_KnowsAWordDocumentAndAWorkbook_AndRefusesMacrosAndTheOldFormats()
    {
        const string word = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
        const string excel = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        Assert.Equal(word, Detect(OfType($"{word}.main+xml")));
        Assert.Equal(excel, Detect(OfType($"{excel}.main+xml")));

        // A .docm and an .xlsm, whatever they are called, and a document that only hides its macros.
        Assert.Null(Detect(OfType("application/vnd.ms-word.document.macroEnabled.main+xml")));
        Assert.Null(Detect(OfType("application/vnd.ms-excel.sheet.macroEnabled.main+xml")));
        Assert.Null(Detect(OfType($"{word}.main+xml", "word/vbaProject.bin")));

        // A .doc or an .xls.
        Assert.Null(Detect([0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]));
        Assert.Null(Detect("PK\x03\x04 and nothing of a zip file"u8.ToArray()));
        Assert.Null(Detect([]));

        static string? Detect(byte[] file) => OfficeContentSniffer.Detect(new MemoryStream(file));
        static byte[] OfType(string type, params string[] also) => Package(
            $"""<Override PartName="/xl/workbook.xml" ContentType="{type}"/>""",
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument", also: also);
    }

    [Theory]
    [InlineData(@"C:\files\report.html", 60, "report.html.pdf")]
    [InlineData("report.PDF", 60, "report.PDF")]
    [InlineData("a\u202Efdp.exe", 60, "afdp.exe.pdf")]
    [InlineData("  ", 60, "file.pdf")]
    [InlineData("a-very-long-name.pdf", 10, "a-very.pdf")]
    public void TheNameOfAFile_EndsInWhatTheFileIs(string sent, int maxLength, string expected) =>
        Assert.Equal(expected, Uploads.NameFor(sent, DocumentContentSniffer.Pdf, maxLength));

    /// <summary>A package whose one part is <c>xl/workbook.xml</c>, beside <paramref name="also"/>.</summary>
    private static byte[] Package(string types, string relationship, string main = "xl/workbook.xml", params string[] also)
    {
        using MemoryStream file = new();
        using (ZipArchive zip = new(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string text) in new[]
            {
                ("[Content_Types].xml", $"""<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">{types}</Types>"""),
                ("_rels/.rels", $"""<Relationships><Relationship Id="rId1" Type="{relationship}" Target="{main}"/></Relationships>"""),
                ("xl/workbook.xml", "<workbook/>"),
            }.Concat(also.Select(name => (name, "part"))))
            {
                using Stream part = zip.CreateEntry(name).Open();
                part.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return file.ToArray();
    }

    [Theory]
    [InlineData(MediaContentSniffer.Mp3)]
    [InlineData(MediaContentSniffer.M4a)]
    [InlineData(MediaContentSniffer.Wav)]
    [InlineData(MediaContentSniffer.Ogg)]
    [InlineData(MediaContentSniffer.WebMAudio)]
    [InlineData(MediaContentSniffer.Mp4)]
    [InlineData(MediaContentSniffer.QuickTime)]
    [InlineData(MediaContentSniffer.WebM)]
    [InlineData(OfficeContentSniffer.Docx)]
    [InlineData(OfficeContentSniffer.Xlsx)]
    public async Task SavedMedia_IsReadBackWithItsContentType(string contentType)
    {
        LocalDiskFileStorage storage = new(root, TimeProvider.System);
        using MemoryStream upload = new([1, 2, 3]);

        StoredFile? stored = await storage.OpenReadAsync(await storage.SaveAsync(upload, contentType));

        Assert.NotNull(stored);
        await using Stream content = stored.Content;
        Assert.Equal(contentType, stored.ContentType);
    }

    [Fact]
    public async Task SavedFile_CanBeReadBackAndDeleted()
    {
        LocalDiskFileStorage storage = new(root, TimeProvider.System);
        using MemoryStream upload = new(PngHeader);

        string key = await storage.SaveAsync(upload, ImageContentSniffer.Png);
        StoredFile? stored = await storage.OpenReadAsync(key);

        Assert.True(LocalDiskFileStorage.IsValidKey(key));
        Assert.NotNull(stored);
        Assert.Equal(ImageContentSniffer.Png, stored.ContentType);
        Assert.Equal(PngHeader.Length, stored.Length);
        await stored.Content.DisposeAsync();

        await storage.DeleteAsync(key);
        Assert.Null(await storage.OpenReadAsync(key));
    }

    [Theory]
    [InlineData("../../etc/passwd")]
    [InlineData("2026/11/../../secret.png")]
    [InlineData("/etc/passwd")]
    [InlineData("2026/11/0193b2c8e5f17d3a9c1b2d3e4f5a6b7c.exe")]
    public async Task MalformedKeys_AreRejectedWithoutTouchingTheDisk(string key)
    {
        LocalDiskFileStorage storage = new(root, TimeProvider.System);

        Assert.False(LocalDiskFileStorage.IsValidKey(key));
        Assert.Null(await storage.OpenReadAsync(key));
    }

    [Fact]
    public async Task AFileThatStopsHalfway_IsNotLeftBehind()
    {
        LocalDiskFileStorage storage = new(root, TimeProvider.System);
        using HalfAFile upload = new();

        await Assert.ThrowsAsync<IOException>(() => storage.SaveAsync(upload, MediaContentSniffer.Mp4));

        Assert.True(upload.SomeWasRead);
        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Gives some bytes and then fails, like the upload of a sender who goes away.</summary>
    private sealed class HalfAFile : Stream
    {
        public bool SomeWasRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (SomeWasRead)
            {
                throw new IOException("The sender went away.");
            }

            SomeWasRead = true;
            return count;
        }

        public override void Flush() => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
