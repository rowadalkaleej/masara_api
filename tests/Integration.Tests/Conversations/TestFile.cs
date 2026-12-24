using Conversations.Contracts;

namespace Integration.Tests.Conversations;

/// <summary>A made-up file: the first bytes of a real one of its type, padded with zeros to a size.</summary>
internal sealed record TestFile(string Name, byte[] Content)
{
    public static TestFile Image(int size = 64) => Of("واجب.png", TestApi.Png, size);

    public static TestFile Pdf(int size = 64) => Of("تقرير.pdf", "%PDF-1.7\n"u8, size);

    public static TestFile Audio(int size = 64) => Of("تسجيل.mp3", "ID3\x04\0\0\0\0\0\0"u8, size);

    public static TestFile Video(int size = 64) => Of("مقطع.mp4", "\0\0\0\u0018ftypisom\0\0\x02\0isommp42"u8, size);

    /// <summary>One file of each kind that is accepted, with the kind and content type it is returned with.</summary>
    public static (TestFile File, string Kind, string ContentType)[] OneOfEach() =>
    [
        (Image(), "Image", "image/png"),
        (Pdf(), "Pdf", "application/pdf"),
        (Audio(), "Audio", "audio/mpeg"),
        (Video(), "Video", "video/mp4"),
    ];

    /// <summary>One file of each kind, one byte over the limit of its kind.</summary>
    public static TestFile[] OneByteTooLarge() =>
    [
        Image((int)AttachmentLimits.ImageMaxBytes + 1),
        Pdf((int)AttachmentLimits.PdfMaxBytes + 1),
        Audio((int)AttachmentLimits.AudioMaxBytes + 1),
        Video((int)AttachmentLimits.VideoMaxBytes + 1),
    ];

    public static TestFile Of(string name, ReadOnlySpan<byte> start, int size = 64)
    {
        byte[] content = new byte[Math.Max(size, start.Length)];
        start.CopyTo(content);
        return new TestFile(name, content);
    }
}
