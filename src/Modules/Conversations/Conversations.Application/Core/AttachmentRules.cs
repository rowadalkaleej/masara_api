using BuildingBlocks.Files;
using Conversations.Contracts;
using Conversations.Domain.Core;
using FluentValidation;

namespace Conversations.Application.Core;

/// <summary>Which files a message may carry. How large each may be says <see cref="FileSizeLimits"/>.</summary>
internal static class AttachmentRules
{
    public static AttachmentKind KindOf(FileFormat format) => format switch
    {
        FileFormat.Image => AttachmentKind.Image,
        FileFormat.Document => AttachmentKind.Pdf,
        FileFormat.Audio => AttachmentKind.Audio,
        FileFormat.Video => AttachmentKind.Video,
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };

    public static IRuleBuilderOptions<T, IReadOnlyList<AttachmentUpload>> WithinFileCount<T>(this IRuleBuilder<T, IReadOnlyList<AttachmentUpload>> files) =>
        files.Must(f => f.Count <= AttachmentLimits.MaxFilesPerMessage)
            .WithErrorCode("conversations.attachments.too_many")
            .WithMessage($"A message has at most {AttachmentLimits.MaxFilesPerMessage} files.");
}
