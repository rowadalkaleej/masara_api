using BuildingBlocks.Files;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.Core;
using SharedKernel;

namespace Conversations.Application.Core;

/// <summary>Checks and stores the files of what is about to be written, such as a message. When its command does not commit they are deleted
/// again.</summary>
internal sealed class AttachmentWrites(UncommittedFiles storage)
{
    /// <summary>Stores all the files, or none when one of them is refused.</summary>
    /// <param name="onlyImages">Refuses the other kinds that a message may carry.</param>
    public async Task<Result<AttachmentFile[]>> StoreAsync(IReadOnlyList<AttachmentUpload> uploads, CancellationToken ct, bool onlyImages = false)
    {
        List<(AttachmentUpload Upload, string ContentType, AttachmentKind Kind)> accepted = [];
        foreach (AttachmentUpload upload in uploads)
        {
            byte[] header = new byte[FileSizeLimits.HeaderLength];
            int read = await upload.Content.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
            upload.Content.Position = 0;
            if (FileSizeLimits.Detect(header.AsSpan(0, read), upload.FileName) is not var (contentType, format)
                || onlyImages && format != FileFormat.Image)
            {
                return onlyImages ? ConversationsErrors.ImageRequired : ConversationsErrors.AttachmentType;
            }

            if (upload.Size > FileSizeLimits.MaxBytes(format))
            {
                return ConversationsErrors.AttachmentTooLarge.WithExtension("maxBytes", FileSizeLimits.MaxBytes(format));
            }

            accepted.Add((upload, contentType, AttachmentRules.KindOf(format)));
        }

        List<AttachmentFile> files = [];
        foreach ((AttachmentUpload upload, string contentType, AttachmentKind kind) in accepted)
        {
            string key = await storage.SaveAsync(upload.Content, contentType, ct);
            files.Add(new AttachmentFile(Uploads.NameFor(upload.FileName, contentType, Attachment.FileNameMaxLength), contentType, kind, upload.Size, key));
        }

        return files.ToArray();
    }
}
