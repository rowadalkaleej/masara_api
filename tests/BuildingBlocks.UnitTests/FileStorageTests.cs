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

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
