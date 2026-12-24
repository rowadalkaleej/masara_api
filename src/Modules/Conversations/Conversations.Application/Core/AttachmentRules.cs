using System.Globalization;
using System.Text;
using BuildingBlocks.Files;
using Conversations.Contracts;
using Conversations.Domain.Core;
using FluentValidation;

namespace Conversations.Application.Core;

/// <summary>Which files a message may carry, how large, and what they are called.</summary>
internal static class AttachmentRules
{
    public const int HeaderLength = MediaContentSniffer.HeaderLength;

    /// <summary>What the file is by its first bytes, or null when it is not one of the kinds a message may carry.</summary>
    public static (string ContentType, AttachmentKind Kind)? Detect(ReadOnlySpan<byte> header, string fileName)
    {
        if (ImageContentSniffer.Detect(header) is { } image)
        {
            return (image, AttachmentKind.Image);
        }

        if (DocumentContentSniffer.Detect(header) is { } pdf)
        {
            return (pdf, AttachmentKind.Pdf);
        }

        return MediaContentSniffer.Detect(header, Path.GetExtension(fileName)) is { } media
            ? (media, media.StartsWith("audio/", StringComparison.Ordinal) ? AttachmentKind.Audio : AttachmentKind.Video)
            : null;
    }

    public static long MaxBytes(AttachmentKind kind) => kind switch
    {
        AttachmentKind.Image => AttachmentLimits.ImageMaxBytes,
        AttachmentKind.Pdf => AttachmentLimits.PdfMaxBytes,
        AttachmentKind.Audio => AttachmentLimits.AudioMaxBytes,
        AttachmentKind.Video => AttachmentLimits.VideoMaxBytes,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>The sender's name for the file, without a path or characters nobody sees, and ending in an extension of
    /// what the file is: a PDF called <c>report.html</c> is saved by its readers as <c>report.html.pdf</c>.</summary>
    public static string NameFor(string fileName, string contentType)
    {
        string name = string.Concat(fileName[(fileName.LastIndexOfAny(['/', '\\']) + 1)..].EnumerateRunes().Where(IsSeen));
        string extension = Path.GetExtension(name);
        string expected = "." + ImageContentSniffer.ExtensionFor(contentType);
        bool fits = extension.Equals(expected, StringComparison.OrdinalIgnoreCase)
            || contentType == ImageContentSniffer.Jpeg && extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
        string stem = (fits ? name[..^extension.Length] : name).Trim();
        extension = fits ? extension : expected;

        int longest = Attachment.FileNameMaxLength - extension.Length;
        if (stem.Length > longest)
        {
            // Never half of a character that takes two.
            stem = stem[..(char.IsHighSurrogate(stem[longest - 1]) ? longest - 1 : longest)];
        }

        return (stem.Length == 0 ? "file" : stem) + extension;
    }

    /// <summary>Not a control character, nor a format character: those can make a name read as another one.</summary>
    private static bool IsSeen(Rune c) => Rune.GetUnicodeCategory(c) is not (UnicodeCategory.Control or UnicodeCategory.Format);

    public static IRuleBuilderOptions<T, IReadOnlyList<AttachmentUpload>> WithinFileCount<T>(this IRuleBuilder<T, IReadOnlyList<AttachmentUpload>> files) =>
        files.Must(f => f.Count <= AttachmentLimits.MaxFilesPerMessage)
            .WithErrorCode("conversations.attachments.too_many")
            .WithMessage($"A message has at most {AttachmentLimits.MaxFilesPerMessage} files.");
}
